using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace JableTop20Tracker
{
    static class Program
    {
        public static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory;
        public static readonly string WatchlistPath = Path.Combine(BaseDir, "watchlist.json");
        public static readonly string ConfigPath = Path.Combine(BaseDir, "push_config.json");
        public static readonly string CachePath = Path.Combine(BaseDir, "jable_cache.json");
        public static readonly string ProbeLogPath = Path.Combine(BaseDir, "last_probe.log");
        public static readonly string ReportPath = Path.Combine(BaseDir, "latest_report.html");
        public static readonly string LogPath = Path.Combine(BaseDir, "last_run.log");

        public static bool IsSafeHttpUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            Uri u;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out u)) return false;
            return u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps;
        }

        public static void OpenUrlWithBrowser(string url, PushConfig cfg)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            bool isLocalKnownFile = string.Equals(url, ReportPath, StringComparison.OrdinalIgnoreCase)
                || string.Equals(url, WatchlistPath, StringComparison.OrdinalIgnoreCase);

            if (!isLocalKnownFile && !IsSafeHttpUrl(url))
            {
                MessageBox.Show("出于安全限制，仅允许打开 http/https 链接。", "安全提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                string customExe = (cfg != null && !string.IsNullOrWhiteSpace(cfg.browserPath)) ? cfg.browserPath.Trim() : "";
                if (!isLocalKnownFile && !string.IsNullOrEmpty(customExe) && File.Exists(customExe))
                {
                    string argPrefix = "";
                    if (cfg.browserIncognito)
                    {
                        string exeName = Path.GetFileName(customExe).ToLowerInvariant();
                        if (exeName.Contains("msedge")) argPrefix = "--inprivate ";
                        else if (exeName.Contains("firefox")) argPrefix = "-private-window ";
                        else argPrefix = "--incognito ";
                    }
                    var psi = new ProcessStartInfo(customExe, argPrefix + "\"" + url + "\"")
                    {
                        UseShellExecute = false
                    };
                    Process.Start(psi);
                    return;
                }

                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法打开链接：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            ConfigureTls();
            ServicePointManager.DefaultConnectionLimit = 32;
            ServicePointManager.Expect100Continue = false;

            bool silent = args != null && args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase));
            bool cli = args != null && args.Any(a => a.Equals("--cli", StringComparison.OrdinalIgnoreCase));

            Storage.EnsureDefaultFiles();

            if (silent || cli)
            {
                RunSilentMode(cli);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }

        static void ConfigureTls()
        {
            try
            {
                // TLS 1.2 (3072) | TLS 1.3 (12288)
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288;
            }
            catch
            {
                try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; }
                catch { }
            }
        }

        static void RunSilentMode(bool consoleOut)
        {
            var logs = new List<string>();
            logs.Add("[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] J助手 v" + AppMeta.Version + " 开始后台检查女优新片...");
            try
            {
                var wl = Storage.LoadWatchlist();
                var cfg = Storage.LoadConfig();
                AppTheme.SetMode(cfg.themeMode);

                var items = Fetcher.FetchAll(wl, cfg, CancellationToken.None, null, msg => logs.Add(msg));
                var newOnly = items.Where(x => x.IsNew).ToList();
                var verifyStats = JableMatcher.VerifyAll(newOnly, cfg, wl, CancellationToken.None, null, msg => logs.Add(msg), false, null);
                logs.Add(string.Format("Jable 索引核验完成（引擎：{0}）：新片候选 {1} 部，命中 {2} 部，未收录 {3} 部，失败 {4} 部。",
                    verifyStats.ActiveEngine ?? "无", newOnly.Count, verifyStats.MatchedCount, verifyStats.NotFoundCount, verifyStats.ErrorCount));
                if (!string.IsNullOrWhiteSpace(verifyStats.ApiErrorMessage))
                    logs.Add("API 告警：" + verifyStats.ApiErrorMessage);
                if (!string.IsNullOrWhiteSpace(verifyStats.DiagnosticSummary))
                    logs.Add("引擎诊断：\n" + verifyStats.DiagnosticSummary);

                var candidates = newOnly
                    .Where(x => (!cfg.onlyJableMatched || x.JableMatched)
                        && (!cfg.onlyChineseSub || x.HasChineseSub)
                        && JableMatcher.IsWithinMaxAge(x, cfg.maxAgeDays))
                    .ToList();

                if (candidates.Count > 0 && cfg.translateToZh)
                {
                    VideoEnricher.BatchTranslateTitles(candidates, CancellationToken.None, msg => logs.Add(msg));
                    VideoEnricher.EnrichAndTranslateAll(candidates, false, true, CancellationToken.None, null, msg => logs.Add(msg));
                }

                logs.Add(string.Format("扫描完成：共抓取 {0} 条近期作品，符合条件未看新片 {1} 条（仅Jable={2}, 仅中字={3}）。",
                    items.Count, candidates.Count, cfg.onlyJableMatched, cfg.onlyChineseSub));

                if (candidates.Count > 0)
                {
                    ReportGenerator.GenerateHtml(candidates, items.Count, ReportPath, "顶级施法材料");

                    bool hasPushChannel = !string.IsNullOrWhiteSpace(cfg.tokenOrUrl) && cfg.channel != "none";
                    bool notificationDelivered = false;

                    if (hasPushChannel)
                    {
                        var pushRes = Pusher.Push(cfg, candidates, "顶级施法材料");
                        logs.Add(string.Format("外部推送结果：成功={0}，信息={1}", pushRes.Success, pushRes.Message));
                        notificationDelivered = pushRes.Success;
                    }
                    else
                    {
                        notificationDelivered = true;
                        if (!consoleOut)
                        {
                            ShowTrayNotification(
                                string.Format("发现 {0} 部 Jable 已收录新片！", candidates.Count),
                                string.Join("、", candidates.Take(5).Select(x => x.ActressName + " " + x.Code)) + (candidates.Count > 5 ? " 等" : "")
                            );
                        }
                    }

                    // Only mark seen AFTER push succeeds (or report/tray notification when no push channel configured) AND autoMarkSeen is enabled
                    if (notificationDelivered && cfg.autoMarkSeen)
                    {
                        var freshWl = Storage.LoadWatchlist();
                        foreach (var it in candidates)
                        {
                            if (!freshWl.seenVideoCodes.Contains(it.Code, StringComparer.OrdinalIgnoreCase))
                                freshWl.seenVideoCodes.Add(it.Code);
                        }
                        Storage.SaveWatchlist(freshWl);
                        logs.Add(string.Format("已自动将 {0} 部新片写入 watchlist.json 已看去重列表。", candidates.Count));
                    }
                    else if (!notificationDelivered)
                    {
                        logs.Add("由于外部推送失败，本次未自动标记已看，待下次重试。");
                    }
                    else
                    {
                        logs.Add("当前未开启 autoMarkSeen，保留新片未看状态。");
                    }
                }
            }
            catch (Exception ex)
            {
                logs.Add("运行异常：" + ex.Message);
            }

            try { Storage.AtomicWriteAllText(LogPath, string.Join(Environment.NewLine, logs) + Environment.NewLine); } catch { }
            if (consoleOut)
            {
                foreach (var l in logs) Console.WriteLine(l);
            }
        }

        static void ShowTrayNotification(string title, string text)
        {
            using (var ni = new NotifyIcon())
            {
                try { ni.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
                catch { ni.Icon = SystemIcons.Information; }
                ni.Visible = true;
                ni.BalloonTipTitle = title;
                ni.BalloonTipText = text + "\n点击打开新片网页报告";
                ni.BalloonTipClicked += (s, e) =>
                {
                    try { Process.Start(new ProcessStartInfo(ReportPath) { UseShellExecute = true }); } catch { }
                };
                ni.ShowBalloonTip(8000);
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 9000)
                {
                    Application.DoEvents();
                    Thread.Sleep(100);
                }
                ni.Visible = false;
            }
        }
    }
}
