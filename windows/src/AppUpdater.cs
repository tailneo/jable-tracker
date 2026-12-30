using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace JableTop20Tracker
{
    public class ReleaseInfo
    {
        public string TagName { get; set; }
        public string CleanVersion { get; set; }
        public string Title { get; set; }
        public string Body { get; set; }
        public string HtmlUrl { get; set; }
        public string AssetName { get; set; }
        public string AssetDownloadUrl { get; set; }
        public string AssetApiUrl { get; set; }
        public long AssetSize { get; set; }
    }

    public class ParsedInvite
    {
        public string Repo { get; set; }
        public string Token { get; set; }
    }

    static class AppUpdater
    {
        const long AutoCheckIntervalMs = 12L * 60L * 60L * 1000L; // 12 hours
        public const string InvitePrefix = "JABLE-UPDATE::";

        static readonly Regex RxInvite = new Regex(@"JABLE-UPDATE::([A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)::([A-Za-z0-9_\-]+)", RegexOptions.Compiled);
        static readonly Regex RxRawToken = new Regex(@"\b(github_pat_[A-Za-z0-9_]+|ghp_[A-Za-z0-9_]+)\b", RegexOptions.Compiled);

        public static long NowUnixMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        public static string NormalizeRepo(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string s = raw.Trim();
            s = Regex.Replace(s, @"^https?://(?:www\.)?github\.com/", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\.git$", "", RegexOptions.IgnoreCase);
            s = s.Trim('/');
            string[] parts = s.Split('/');
            if (parts.Length >= 2 && !string.IsNullOrWhiteSpace(parts[0]) && !string.IsNullOrWhiteSpace(parts[1]))
            {
                return parts[0].Trim() + "/" + parts[1].Trim();
            }
            return "";
        }

        public static ParsedInvite ParseInviteText(string text, string fallbackRepo)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var m = RxInvite.Match(text);
            if (m.Success)
            {
                return new ParsedInvite
                {
                    Repo = NormalizeRepo(m.Groups[1].Value),
                    Token = m.Groups[2].Value.Trim()
                };
            }
            var tm = RxRawToken.Match(text);
            if (tm.Success)
            {
                string repo = NormalizeRepo(fallbackRepo);
                if (string.IsNullOrEmpty(repo)) repo = NormalizeRepo(AppMeta.DefaultGitHubRepo);
                return new ParsedInvite
                {
                    Repo = repo,
                    Token = tm.Groups[1].Value.Trim()
                };
            }
            return null;
        }

        public static ParsedInvite DetectInviteInClipboard(string fallbackRepo)
        {
            try
            {
                if (!Clipboard.ContainsText()) return null;
                string txt = Clipboard.GetText();
                return ParseInviteText(txt, fallbackRepo);
            }
            catch
            {
                return null;
            }
        }

        public static string BuildShareInviteText(string repo, string token)
        {
            string cleanRepo = NormalizeRepo(repo);
            string cleanToken = (token ?? "").Trim();
            if (string.IsNullOrEmpty(cleanRepo) || string.IsNullOrEmpty(cleanToken)) return "";
            return "【J助手 · 好友更新口令】\r\n"
                + "复制整段消息后，打开 Windows 或安卓版 J助手 → 检查更新，即可一键开启自动更新：\r\n"
                + InvitePrefix + cleanRepo + "::" + cleanToken;
        }

        public static string StripVersionPrefix(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return "";
            string s = tag.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            return s.Trim();
        }

        // Proper SemVer comparison supporting pre-release suffixes (e.g. 1.6.0 > 1.6.0-beta1 > 1.6.0-alpha2 > 1.5.9)
        public static int CompareVersions(string v1, string v2)
        {
            string s1 = StripVersionPrefix(v1);
            string s2 = StripVersionPrefix(v2);

            string core1 = s1, pre1 = "";
            string core2 = s2, pre2 = "";

            int plus1 = core1.IndexOf('+');
            if (plus1 >= 0) core1 = core1.Substring(0, plus1);
            int plus2 = core2.IndexOf('+');
            if (plus2 >= 0) core2 = core2.Substring(0, plus2);

            int dash1 = core1.IndexOf('-');
            if (dash1 >= 0) { pre1 = core1.Substring(dash1 + 1).Trim(); core1 = core1.Substring(0, dash1); }
            int dash2 = core2.IndexOf('-');
            if (dash2 >= 0) { pre2 = core2.Substring(dash2 + 1).Trim(); core2 = core2.Substring(0, dash2); }

            string[] a = core1.Split('.');
            string[] b = core2.Split('.');
            int maxLen = Math.Max(a.Length, b.Length);
            for (int i = 0; i < maxLen; i++)
            {
                int n1 = i < a.Length ? ParseLeadingInt(a[i]) : 0;
                int n2 = i < b.Length ? ParseLeadingInt(b[i]) : 0;
                if (n1 != n2) return n1.CompareTo(n2);
            }

            // Core versions equal -> compare pre-release (release > pre-release)
            bool hasPre1 = !string.IsNullOrEmpty(pre1);
            bool hasPre2 = !string.IsNullOrEmpty(pre2);
            if (!hasPre1 && !hasPre2) return 0;
            if (!hasPre1 && hasPre2) return 1;
            if (hasPre1 && !hasPre2) return -1;

            string[] pa = pre1.Split('.');
            string[] pb = pre2.Split('.');
            int pMax = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < pMax; i++)
            {
                if (i >= pa.Length) return -1;
                if (i >= pb.Length) return 1;
                int pi1, pi2;
                bool isNum1 = int.TryParse(pa[i], out pi1);
                bool isNum2 = int.TryParse(pb[i], out pi2);
                if (isNum1 && isNum2)
                {
                    if (pi1 != pi2) return pi1.CompareTo(pi2);
                }
                else
                {
                    int cmp = string.Compare(pa[i], pb[i], StringComparison.OrdinalIgnoreCase);
                    if (cmp != 0) return cmp;
                }
            }
            return 0;
        }

        static int ParseLeadingInt(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return 0;
            var m = Regex.Match(s, @"\d+");
            if (!m.Success) return 0;
            int v;
            return int.TryParse(m.Value, out v) ? v : 0;
        }

        public static ReleaseInfo FetchLatestRelease(string repo, string token, CancellationToken ct)
        {
            string cleanRepo = NormalizeRepo(repo);
            if (string.IsNullOrEmpty(cleanRepo))
                throw new InvalidOperationException("GitHub 仓库格式无效，应为 用户名/仓库名。");

            string apiUrl = "https://api.github.com/repos/" + cleanRepo + "/releases/latest";
            var req = (HttpWebRequest)WebRequest.Create(apiUrl);
            HttpHelper.ApplyNetworkTuning(req);
            req.Method = "GET";
            req.Timeout = 12000;
            req.ReadWriteTimeout = 15000;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.Accept = "application/vnd.github+json";
            req.UserAgent = "JableTracker-Windows/" + AppMeta.Version;
            if (!string.IsNullOrWhiteSpace(token))
            {
                req.Headers.Add("Authorization", "Bearer " + token.Trim());
            }

            string json;
            try
            {
                using (ct.Register(() => { try { req.Abort(); } catch { } }))
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    json = sr.ReadToEnd();
                }
            }
            catch (WebException wex)
            {
                int sc = 0;
                using (var r = wex.Response as HttpWebResponse)
                {
                    if (r != null) sc = (int)r.StatusCode;
                }
                if (sc == 404)
                    throw new InvalidOperationException("未找到该仓库的 Release（HTTP 404），请确认仓库名正确或私密仓库已填写只读更新密钥。");
                if (sc == 401 || sc == 403)
                    throw new InvalidOperationException("更新密钥无效或已过期（HTTP " + sc + "），请重新填写有效的只读 Token。");
                if (sc > 0)
                    throw new InvalidOperationException("GitHub 返回异常状态码：HTTP " + sc);
                throw;
            }

            var js = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
            var root = js.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException("无法解析 GitHub Release JSON。");

            var info = new ReleaseInfo
            {
                TagName = GetStr(root, "tag_name"),
                Title = GetStr(root, "name"),
                Body = GetStr(root, "body"),
                HtmlUrl = GetStr(root, "html_url")
            };
            info.CleanVersion = StripVersionPrefix(info.TagName);
            if (string.IsNullOrEmpty(info.Title)) info.Title = info.TagName;
            if (string.IsNullOrEmpty(info.HtmlUrl)) info.HtmlUrl = "https://github.com/" + cleanRepo + "/releases";

            var assets = root.ContainsKey("assets") ? root["assets"] as object[] : null;
            if (assets != null)
            {
                Dictionary<string, object> preferred = null;
                Dictionary<string, object> fallbackExe = null;

                foreach (var obj in assets)
                {
                    var a = obj as Dictionary<string, object>;
                    if (a == null) continue;
                    string name = GetStr(a, "name");
                    if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;

                    if (name.StartsWith("JableTracker-v", StringComparison.OrdinalIgnoreCase))
                    {
                        preferred = a;
                        break;
                    }
                    if (fallbackExe == null) fallbackExe = a;
                }

                var chosen = preferred ?? fallbackExe;
                if (chosen != null)
                {
                    info.AssetName = GetStr(chosen, "name");
                    info.AssetDownloadUrl = GetStr(chosen, "browser_download_url");
                    info.AssetApiUrl = GetStr(chosen, "url");
                    info.AssetSize = GetLong(chosen, "size");
                }
            }

            if (string.IsNullOrEmpty(info.CleanVersion))
                throw new InvalidDataException("无法解析版本号（tag_name 为空）。");
            return info;
        }

        static string GetStr(Dictionary<string, object> map, string key)
        {
            if (map == null || !map.ContainsKey(key) || map[key] == null) return "";
            return Convert.ToString(map[key]).Trim();
        }

        static long GetLong(Dictionary<string, object> map, string key)
        {
            if (map == null || !map.ContainsKey(key) || map[key] == null) return 0L;
            try { return Convert.ToInt64(map[key]); }
            catch { return 0L; }
        }

        public static void CheckOnLaunchIfNeeded(Form owner, PushConfig config, Action<string> onStatus)
        {
            if (owner == null || config == null || !config.autoCheckUpdate) return;
            string repo = NormalizeRepo(config.githubRepo);
            if (string.IsNullOrEmpty(repo)) return;

            long now = NowUnixMs();
            if (config.lastUpdateCheckMs > 0 && (now - config.lastUpdateCheckMs) < AutoCheckIntervalMs)
                return;

            string token = (config.githubToken ?? "").Trim();
            Task.Run(() =>
            {
                try
                {
                    var info = FetchLatestRelease(repo, token, CancellationToken.None);
                    config.lastUpdateCheckMs = NowUnixMs();
                    Storage.SaveConfig(config);

                    if (CompareVersions(info.CleanVersion, AppMeta.Version) > 0)
                    {
                        if (!owner.IsDisposed && owner.IsHandleCreated)
                        {
                            owner.BeginInvoke((Action)(() =>
                            {
                                if (owner.IsDisposed) return;
                                if (onStatus != null) onStatus("发现新版本 " + info.TagName + "，点击「检查更新」可一键升级");
                                ShowUpdateAvailableDialog(owner, config, info);
                            }));
                        }
                    }
                }
                catch
                {
                    // Silent on startup auto-check failure
                }
            });
        }

        public static void ShowUpdateAvailableDialog(Form owner, PushConfig config, ReleaseInfo info)
        {
            if (owner == null || owner.IsDisposed || info == null) return;
            string sizeStr = info.AssetSize > 0
                ? string.Format("（约 {0:0.00} MB）", info.AssetSize / (1024.0 * 1024.0))
                : "";
            string notes = !string.IsNullOrWhiteSpace(info.Body) ? info.Body.Replace("\r\n", "\n").Replace("\n", "\r\n") : "包含最新功能优化与问题修复。";

            bool startDownload = false;
            using (var dlg = new Form())
            {
                dlg.AutoScaleMode = AutoScaleMode.None;
                dlg.Text = "发现新版本 " + info.TagName;
                dlg.Size = UiScale.Sz(560, 420);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.Font = new Font("Microsoft YaHei UI", 9.5f);
                dlg.Padding = UiScale.P(16, 14, 16, 14);
                try { dlg.Icon = owner.Icon; } catch { }

                var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                var lblHead = new Label
                {
                    AutoSize = true,
                    Tag = "primary",
                    Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold),
                    Text = string.Format("当前版本：v{0}   →   最新版本：{1} {2}", AppMeta.Version, info.TagName, sizeStr),
                    Margin = UiScale.P(0, 0, 0, 6)
                };

                var lblAsset = new Label
                {
                    AutoSize = true,
                    Tag = "muted",
                    Text = !string.IsNullOrEmpty(info.AssetName)
                        ? ("安装包文件：" + info.AssetName)
                        : "未在该 Release 中检测到 Windows .exe 资产，可前往 GitHub 手动下载。",
                    Margin = UiScale.P(0, 0, 0, 8)
                };

                var txtNotes = new TextBox
                {
                    Dock = DockStyle.Fill,
                    Multiline = true,
                    ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical,
                    Text = notes,
                    Margin = UiScale.P(0, 0, 0, 12)
                };

                var btnRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false };
                var btnLater = AppTheme.MakeDialogButton("稍后再说", "neutral");
                btnLater.Click += (s, e) => dlg.Close();

                var btnWeb = AppTheme.MakeDialogButton("浏览器查看 Release", "card");
                btnWeb.Click += (s, e) => Program.OpenUrlWithBrowser(info.HtmlUrl, config);

                bool canDirectDownload = !string.IsNullOrEmpty(info.AssetDownloadUrl) || !string.IsNullOrEmpty(info.AssetApiUrl);
                var btnDl = AppTheme.MakeDialogButton("立即下载并自动更新", "primary");
                btnDl.Enabled = canDirectDownload;
                btnDl.Click += (s, e) => { startDownload = true; dlg.Close(); };

                btnRow.Controls.Add(btnDl);
                btnRow.Controls.Add(btnWeb);
                btnRow.Controls.Add(btnLater);

                tbl.Controls.Add(lblHead, 0, 0);
                tbl.Controls.Add(lblAsset, 0, 1);
                tbl.Controls.Add(txtNotes, 0, 2);
                tbl.Controls.Add(btnRow, 0, 3);
                dlg.Controls.Add(tbl);

                AppTheme.ApplyToForm(dlg);
                dlg.ShowDialog(owner);
            }

            if (startDownload)
            {
                StartDownloadAndSelfUpdate(owner, config, info);
            }
        }

        public static void StartDownloadAndSelfUpdate(Form owner, PushConfig config, ReleaseInfo info)
        {
            if (owner == null || owner.IsDisposed || info == null) return;

            var cts = new CancellationTokenSource();
            string downloadedPath = null;
            string errorMsg = null;

            using (var dlg = new Form())
            {
                dlg.AutoScaleMode = AutoScaleMode.None;
                dlg.Text = "正在下载更新 " + info.TagName;
                dlg.Size = UiScale.Sz(480, 190);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.ControlBox = false;
                dlg.Font = new Font("Microsoft YaHei UI", 9.5f);
                dlg.Padding = UiScale.P(18, 16, 18, 14);
                try { dlg.Icon = owner.Icon; } catch { }

                var lblProgress = new Label
                {
                    Dock = DockStyle.Top,
                    Height = UiScale.S(34),
                    Tag = "primary",
                    Text = "正在连接 GitHub 下载新版程序...",
                    TextAlign = ContentAlignment.MiddleLeft
                };

                var pb = new ProgressBar
                {
                    Dock = DockStyle.Top,
                    Height = UiScale.S(24),
                    Style = ProgressBarStyle.Marquee,
                    Minimum = 0,
                    Maximum = 100
                };

                var btnRow = new FlowLayoutPanel
                {
                    Dock = DockStyle.Bottom,
                    FlowDirection = FlowDirection.RightToLeft,
                    Height = UiScale.S(40),
                    Padding = UiScale.P(0, 6, 0, 0)
                };
                var btnCancel = AppTheme.MakeDialogButton("取消下载", "neutral");
                btnCancel.Click += (s, e) =>
                {
                    btnCancel.Enabled = false;
                    lblProgress.Text = "正在取消下载...";
                    try { cts.Cancel(); } catch { }
                };
                btnRow.Controls.Add(btnCancel);

                dlg.Controls.Add(btnRow);
                dlg.Controls.Add(pb);
                dlg.Controls.Add(lblProgress);
                AppTheme.ApplyToForm(dlg);

                dlg.Shown += (s, e) =>
                {
                    Task.Run(() =>
                    {
                        try
                        {
                            string updatesDir = Path.Combine(Program.BaseDir, "updates");
                            if (!Directory.Exists(updatesDir)) Directory.CreateDirectory(updatesDir);
                            string safeName = "JableTracker-" + Regex.Replace(info.CleanVersion ?? "new", @"[^A-Za-z0-9._-]", "_") + ".exe.download";
                            string targetFile = Path.Combine(updatesDir, safeName);

                            DownloadAsset(config != null ? (config.githubToken ?? "").Trim() : "", info, targetFile, cts.Token, (readBytes, totalBytes) =>
                            {
                                if (dlg.IsDisposed || !dlg.IsHandleCreated) return;
                                try
                                {
                                    dlg.BeginInvoke((Action)(() =>
                                    {
                                        if (dlg.IsDisposed) return;
                                        if (totalBytes > 0)
                                        {
                                            int pct = (int)Math.Min(100L, (readBytes * 100L) / totalBytes);
                                            if (pb.Style != ProgressBarStyle.Continuous) pb.Style = ProgressBarStyle.Continuous;
                                            pb.Value = pct;
                                            lblProgress.Text = string.Format("已下载 {0}%（{1:0.00} MB / {2:0.00} MB）",
                                                pct, readBytes / (1024.0 * 1024.0), totalBytes / (1024.0 * 1024.0));
                                        }
                                        else
                                        {
                                            lblProgress.Text = string.Format("已下载 {0:0.00} MB...", readBytes / (1024.0 * 1024.0));
                                        }
                                    }));
                                }
                                catch { }
                            });

                            ValidateDownloadedExe(targetFile);
                            downloadedPath = targetFile;
                        }
                        catch (OperationCanceledException)
                        {
                            errorMsg = "CANCELLED";
                        }
                        catch (Exception ex)
                        {
                            errorMsg = ex.Message;
                        }
                        finally
                        {
                            if (!dlg.IsDisposed && dlg.IsHandleCreated)
                            {
                                try { dlg.BeginInvoke((Action)(() => { if (!dlg.IsDisposed) dlg.Close(); })); }
                                catch { }
                            }
                        }
                    });
                };

                dlg.ShowDialog(owner);
            }
            cts.Dispose();

            if (errorMsg == "CANCELLED") return;

            if (!string.IsNullOrEmpty(errorMsg) || string.IsNullOrEmpty(downloadedPath))
            {
                MessageBox.Show(owner,
                    "下载更新失败：\n" + (errorMsg ?? "未知错误") + "\n\n请检查网络或 GitHub Token 后重试。",
                    "更新失败",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }

            try
            {
                LaunchSelfUpdateScript(downloadedPath);
                Application.Exit();
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner,
                    "新版本已下载至：\n" + downloadedPath + "\n\n但自动替换启动失败：" + ex.Message + "\n请手动替换运行。",
                    "自动替换失败",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        static void DownloadAsset(string token, ReleaseInfo info, string destPath, CancellationToken ct, Action<long, long> onProgress)
        {
            bool usePrivateApi = !string.IsNullOrWhiteSpace(token) && !string.IsNullOrWhiteSpace(info.AssetApiUrl);
            string downloadUrl = usePrivateApi ? info.AssetApiUrl : info.AssetDownloadUrl;
            if (string.IsNullOrWhiteSpace(downloadUrl))
                throw new InvalidOperationException("未找到可用的安装包下载地址。");

            // Handle private GitHub release asset API redirect manually so Authorization header is NOT forwarded to S3
            if (usePrivateApi)
            {
                var req1 = (HttpWebRequest)WebRequest.Create(downloadUrl);
                HttpHelper.ApplyNetworkTuning(req1);
                req1.Method = "GET";
                req1.Timeout = 15000;
                req1.ReadWriteTimeout = 30000;
                req1.AllowAutoRedirect = false;
                req1.UserAgent = "JableTracker-Windows/" + AppMeta.Version;
                req1.Accept = "application/octet-stream";
                req1.Headers.Add("Authorization", "Bearer " + token);

                using (ct.Register(() => { try { req1.Abort(); } catch { } }))
                using (var resp1 = (HttpWebResponse)req1.GetResponse())
                {
                    int sc = (int)resp1.StatusCode;
                    if (sc >= 300 && sc < 400)
                    {
                        string loc = resp1.Headers["Location"];
                        if (string.IsNullOrWhiteSpace(loc))
                            throw new InvalidOperationException("GitHub 未返回有效的重定向下载地址。");
                        StreamDownloadToFile(loc, null, info.AssetSize, destPath, ct, onProgress);
                        return;
                    }
                    if (sc >= 200 && sc < 300)
                    {
                        long total = resp1.ContentLength > 0 ? resp1.ContentLength : info.AssetSize;
                        CopyStreamToFile(resp1.GetResponseStream(), total, destPath, ct, onProgress);
                        return;
                    }
                    throw new InvalidOperationException("下载请求返回 HTTP " + sc);
                }
            }

            StreamDownloadToFile(downloadUrl, null, info.AssetSize, destPath, ct, onProgress);
        }

        static void StreamDownloadToFile(string url, string bearerToken, long expectedSize, string destPath, CancellationToken ct, Action<long, long> onProgress)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            HttpHelper.ApplyNetworkTuning(req);
            req.Method = "GET";
            req.Timeout = 20000;
            req.ReadWriteTimeout = 30000;
            req.AllowAutoRedirect = true;
            req.UserAgent = "JableTracker-Windows/" + AppMeta.Version;
            if (!string.IsNullOrWhiteSpace(bearerToken))
            {
                req.Accept = "application/octet-stream";
                req.Headers.Add("Authorization", "Bearer " + bearerToken);
            }

            using (ct.Register(() => { try { req.Abort(); } catch { } }))
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                int sc = (int)resp.StatusCode;
                if (sc < 200 || sc >= 300)
                    throw new InvalidOperationException("下载失败（HTTP " + sc + "）");
                long total = resp.ContentLength > 0 ? resp.ContentLength : expectedSize;
                CopyStreamToFile(resp.GetResponseStream(), total, destPath, ct, onProgress);
            }
        }

        static void CopyStreamToFile(Stream src, long totalBytes, string destPath, CancellationToken ct, Action<long, long> onProgress)
        {
            if (src == null) throw new InvalidOperationException("响应流为空。");
            try
            {
                using (var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buf = new byte[32768];
                    long readTotal = 0;
                    var sw = Stopwatch.StartNew();
                    long lastUiMs = -200;
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        fs.Write(buf, 0, n);
                        readTotal += n;
                        if (onProgress != null && (sw.ElapsedMilliseconds - lastUiMs) >= 120)
                        {
                            lastUiMs = sw.ElapsedMilliseconds;
                            onProgress(readTotal, totalBytes);
                        }
                    }
                    fs.Flush(true);
                    if (onProgress != null) onProgress(readTotal, totalBytes);
                }
            }
            catch
            {
                try { if (File.Exists(destPath)) File.Delete(destPath); } catch { }
                throw;
            }
        }

        static void ValidateDownloadedExe(string path)
        {
            if (!File.Exists(path)) throw new InvalidDataException("下载文件不存在。");
            var fi = new FileInfo(path);
            if (fi.Length < 65536)
                throw new InvalidDataException("下载的文件体积异常过小（" + fi.Length + " 字节），可能不是有效的可执行文件。");

            byte[] header = new byte[2];
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                int r = fs.Read(header, 0, 2);
                if (r < 2 || header[0] != 0x4D || header[1] != 0x5A) // 'M', 'Z'
                    throw new InvalidDataException("下载文件未通过 Windows PE 头 (MZ) 校验，已取消安装。");
            }
        }

        static void LaunchSelfUpdateScript(string newExePath)
        {
            string currentExe = Application.ExecutablePath;
            string backupExe = currentExe + ".old";
            int pid = Process.GetCurrentProcess().Id;
            string scriptPath = Path.Combine(Path.GetTempPath(), "jable_update_" + pid + ".cmd");

            var sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("chcp 65001 >nul");
            sb.AppendLine("set \"TARGET=" + currentExe + "\"");
            sb.AppendLine("set \"BACKUP=" + backupExe + "\"");
            sb.AppendLine("set \"NEWFILE=" + newExePath + "\"");
            sb.AppendLine("set /a TRIES=0");
            sb.AppendLine(":WAITLOOP");
            sb.AppendLine("tasklist /FI \"PID eq " + pid + "\" 2>nul | find \"" + pid + "\" >nul");
            sb.AppendLine("if %errorlevel%==0 (");
            sb.AppendLine("  set /a TRIES+=1");
            sb.AppendLine("  if %TRIES% GEQ 60 goto SWAP");
            sb.AppendLine("  ping -n 2 127.0.0.1 >nul");
            sb.AppendLine("  goto WAITLOOP");
            sb.AppendLine(")");
            sb.AppendLine(":SWAP");
            sb.AppendLine("ping -n 2 127.0.0.1 >nul");
            sb.AppendLine("if exist \"%BACKUP%\" del /f /q \"%BACKUP%\" >nul 2>&1");
            sb.AppendLine("move /y \"%TARGET%\" \"%BACKUP%\" >nul 2>&1");
            sb.AppendLine("if errorlevel 1 goto LAUNCH_FALLBACK");
            sb.AppendLine("move /y \"%NEWFILE%\" \"%TARGET%\" >nul 2>&1");
            sb.AppendLine("if errorlevel 1 (");
            sb.AppendLine("  move /y \"%BACKUP%\" \"%TARGET%\" >nul 2>&1");
            sb.AppendLine("  goto LAUNCH_FALLBACK");
            sb.AppendLine(")");
            sb.AppendLine("del /f /q \"%BACKUP%\" >nul 2>&1");
            sb.AppendLine("start \"\" \"%TARGET%\"");
            sb.AppendLine("goto CLEANUP");
            sb.AppendLine(":LAUNCH_FALLBACK");
            sb.AppendLine("start \"\" \"%TARGET%\"");
            sb.AppendLine(":CLEANUP");
            sb.AppendLine("del /f /q \"%~f0\" >nul 2>&1");

            File.WriteAllText(scriptPath, sb.ToString(), new UTF8Encoding(false));

            var psi = new ProcessStartInfo("cmd.exe", "/c \"" + scriptPath + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
        }
    }
}
