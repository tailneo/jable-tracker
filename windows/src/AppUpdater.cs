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
        public long AssetSize { get; set; }
        public string Channel { get; set; } // "GitHub API" or "GitHub 公开页"
    }

    static class AppUpdater
    {
        const long AutoCheckIntervalMs = 12L * 60L * 60L * 1000L; // 12 hours

        static readonly Regex RxTagFromLocation = new Regex(@"/releases/tag/([^/?#]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxAssetHref = new Regex(@"href=""(/[^""]+/releases/download/[^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxMarkdownBody = new Regex(@"<div[^>]*class=""[^""]*markdown-body[^""]*""[^>]*>([\s\S]*?)</div>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxBlockBreak = new Regex(@"</(?:p|li|h[1-6]|div|tr)>|<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxHtmlTag = new Regex(@"<[^>]+>", RegexOptions.Compiled);

        public static long NowUnixMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        public static string ResolvePublicRepo(PushConfig config)
        {
            string raw = (config != null && !string.IsNullOrWhiteSpace(config.githubRepo))
                ? config.githubRepo
                : AppMeta.DefaultGitHubRepo;
            string clean = NormalizeRepo(raw);
            return string.IsNullOrEmpty(clean) ? AppMeta.DefaultGitHubRepo : clean;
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

        public static string StripVersionPrefix(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return "";
            string s = tag.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            return s.Trim();
        }

        // Proper SemVer comparison supporting pre-release suffixes (e.g. 1.6.7 > 1.6.7-rc1 > 1.6.6)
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

        public static void CleanupOldUpdateArtifacts()
        {
            try
            {
                string oldExe = Application.ExecutablePath + ".old";
                if (File.Exists(oldExe))
                {
                    try { File.Delete(oldExe); } catch { }
                }
                string updatesDir = Path.Combine(Program.BaseDir, "updates");
                if (Directory.Exists(updatesDir))
                {
                    foreach (string f in Directory.GetFiles(updatesDir, "*.download"))
                    {
                        try { File.Delete(f); } catch { }
                    }
                }
            }
            catch { }
        }

        /// <summary>
        /// Dual-channel public GitHub Releases lookup:
        /// 1) GitHub Public REST API (fast rich JSON with body + exact byte sizes)
        /// 2) Automatic zero-rate-limit Web Fallback (/releases/latest 302 + /releases/expanded_assets/<tag> + /releases/tag/<tag>)
        ///    so shared proxy IPs hitting api.github.com 60/hr rate limits STILL update seamlessly!
        /// </summary>
        public static ReleaseInfo FetchLatestRelease(string repo, CancellationToken ct)
        {
            string cleanRepo = NormalizeRepo(repo);
            if (string.IsNullOrEmpty(cleanRepo)) cleanRepo = AppMeta.DefaultGitHubRepo;

            Exception apiErr = null;
            try
            {
                var apiInfo = FetchViaGitHubApi(cleanRepo, ct);
                if (apiInfo != null && !string.IsNullOrEmpty(apiInfo.CleanVersion))
                    return apiInfo;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { apiErr = ex; }

            ct.ThrowIfCancellationRequested();

            try
            {
                var webInfo = FetchViaPublicWebPages(cleanRepo, ct);
                if (webInfo != null && !string.IsNullOrEmpty(webInfo.CleanVersion))
                    return webInfo;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception webEx)
            {
                string detail = apiErr != null
                    ? string.Format("GitHub API 失败（{0}），公开网页回退亦失败（{1}）", apiErr.Message, webEx.Message)
                    : webEx.Message;
                throw new InvalidOperationException(detail, webEx);
            }

            throw new InvalidOperationException("未能从 GitHub 获取最新版本信息，请检查网络连接。");
        }

        static ReleaseInfo FetchViaGitHubApi(string cleanRepo, CancellationToken ct)
        {
            string apiUrl = "https://api.github.com/repos/" + cleanRepo + "/releases/latest";
            var req = (HttpWebRequest)WebRequest.Create(apiUrl);
            HttpHelper.ApplyNetworkTuning(req);
            req.Method = "GET";
            req.Timeout = 8000;
            req.ReadWriteTimeout = 10000;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.Accept = "application/vnd.github+json";
            req.UserAgent = "JableTracker-Windows/" + AppMeta.Version;

            string json;
            using (ct.Register(() => { try { req.Abort(); } catch { } }))
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                json = sr.ReadToEnd();
            }

            var js = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
            var root = js.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException("无法解析 GitHub Release JSON。");

            var info = new ReleaseInfo
            {
                TagName = GetStr(root, "tag_name"),
                Title = GetStr(root, "name"),
                Body = GetStr(root, "body"),
                HtmlUrl = GetStr(root, "html_url"),
                Channel = "GitHub API"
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
                    info.AssetSize = GetLong(chosen, "size");
                }
            }

            if (string.IsNullOrEmpty(info.CleanVersion))
                throw new InvalidDataException("无法解析版本号（tag_name 为空）。");
            return info;
        }

        static ReleaseInfo FetchViaPublicWebPages(string cleanRepo, CancellationToken ct)
        {
            // Step 1: Resolve latest tag via zero-rate-limit HTTP 302 redirect on /releases/latest
            string latestUrl = "https://github.com/" + cleanRepo + "/releases/latest";
            string tag = "";
            var req = (HttpWebRequest)WebRequest.Create(latestUrl);
            HttpHelper.ApplyNetworkTuning(req);
            req.Method = "GET";
            req.AllowAutoRedirect = false;
            req.Timeout = 10000;
            req.ReadWriteTimeout = 10000;
            req.UserAgent = "JableTracker-Windows/" + AppMeta.Version;

            using (ct.Register(() => { try { req.Abort(); } catch { } }))
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                string loc = resp.Headers["Location"] ?? "";
                var m = RxTagFromLocation.Match(loc);
                if (m.Success) tag = Uri.UnescapeDataString(m.Groups[1].Value.Trim());
                else if (resp.ResponseUri != null)
                {
                    var m2 = RxTagFromLocation.Match(resp.ResponseUri.AbsoluteUri);
                    if (m2.Success) tag = Uri.UnescapeDataString(m2.Groups[1].Value.Trim());
                }
            }

            if (string.IsNullOrEmpty(tag))
                throw new InvalidDataException("未能从 GitHub 公开 Release 页面解析最新版本号。");

            var info = new ReleaseInfo
            {
                TagName = tag,
                CleanVersion = StripVersionPrefix(tag),
                Title = "J助手 " + tag,
                HtmlUrl = "https://github.com/" + cleanRepo + "/releases/tag/" + Uri.EscapeDataString(tag),
                Channel = "GitHub 公开页"
            };

            // Step 2: Fetch expanded_assets HTML to get exact .exe asset name & direct download URL
            string assetsUrl = "https://github.com/" + cleanRepo + "/releases/expanded_assets/" + Uri.EscapeDataString(tag);
            string assetsHtml = HttpGetText(assetsUrl, 10000, ct);
            if (!string.IsNullOrEmpty(assetsHtml))
            {
                string preferredHref = null;
                string fallbackHref = null;
                foreach (Match am in RxAssetHref.Matches(assetsHtml))
                {
                    string href = am.Groups[1].Value;
                    if (!href.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    string fname = Path.GetFileName(href);
                    if (fname != null && fname.StartsWith("JableTracker-v", StringComparison.OrdinalIgnoreCase))
                    {
                        preferredHref = href;
                        break;
                    }
                    if (fallbackHref == null) fallbackHref = href;
                }
                string chosenHref = preferredHref ?? fallbackHref;
                if (!string.IsNullOrEmpty(chosenHref))
                {
                    info.AssetName = Uri.UnescapeDataString(Path.GetFileName(chosenHref));
                    info.AssetDownloadUrl = "https://github.com" + chosenHref;
                }
            }

            // Fallback canonical download URL if expanded_assets HTML layout changes
            if (string.IsNullOrEmpty(info.AssetDownloadUrl))
            {
                info.AssetName = "JableTracker-" + tag + ".exe";
                info.AssetDownloadUrl = "https://github.com/" + cleanRepo + "/releases/download/"
                    + Uri.EscapeDataString(tag) + "/" + Uri.EscapeDataString(info.AssetName);
            }

            // Step 3 (best-effort): Parse release notes from /releases/tag/<tag>
            try
            {
                string tagHtml = HttpGetText(info.HtmlUrl, 7000, ct);
                if (!string.IsNullOrEmpty(tagHtml))
                {
                    var mb = RxMarkdownBody.Match(tagHtml);
                    if (mb.Success)
                    {
                        string rawBody = RxBlockBreak.Replace(mb.Groups[1].Value, "\n");
                        rawBody = RxHtmlTag.Replace(rawBody, "");
                        rawBody = WebUtility.HtmlDecode(rawBody);
                        var lines = rawBody.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        var cleanLines = new List<string>();
                        foreach (string line in lines)
                        {
                            string t = Regex.Replace(line, @"\s+", " ").Trim();
                            if (!string.IsNullOrEmpty(t)) cleanLines.Add(t);
                        }
                        if (cleanLines.Count > 0) info.Body = string.Join("\n", cleanLines.ToArray());
                    }
                }
            }
            catch { }

            return info;
        }

        static string HttpGetText(string url, int timeoutMs, CancellationToken ct)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            HttpHelper.ApplyNetworkTuning(req);
            req.Method = "GET";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.UserAgent = "JableTracker-Windows/" + AppMeta.Version;
            using (ct.Register(() => { try { req.Abort(); } catch { } }))
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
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
            CleanupOldUpdateArtifacts();
            if (owner == null || config == null || !config.autoCheckUpdate) return;
            string repo = ResolvePublicRepo(config);

            long now = NowUnixMs();
            if (config.lastUpdateCheckMs > 0 && (now - config.lastUpdateCheckMs) < AutoCheckIntervalMs)
                return;

            Task.Run(() =>
            {
                try
                {
                    var info = FetchLatestRelease(repo, CancellationToken.None);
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

        /// <summary>
        /// One-click manual update check triggered from the top bar button (no private token/config gate!).
        /// </summary>
        public static async Task CheckManuallyAsync(Form owner, PushConfig config, Button triggerButton, Action<string> onStatus)
        {
            if (owner == null || owner.IsDisposed) return;
            string repo = ResolvePublicRepo(config);
            string origBtnText = triggerButton != null ? triggerButton.Text : "检查更新";

            try
            {
                while (!owner.IsDisposed)
                {
                    if (triggerButton != null && !triggerButton.IsDisposed)
                    {
                        triggerButton.Enabled = false;
                        triggerButton.Text = "检查中...";
                    }
                    if (onStatus != null) onStatus("正在从 GitHub 公开仓库检查最新版本...");

                    bool wantRetry = false;
                    try
                    {
                        var info = await Task.Run(() => FetchLatestRelease(repo, CancellationToken.None));
                        if (config != null)
                        {
                            config.githubRepo = repo;
                            config.lastUpdateCheckMs = NowUnixMs();
                            Storage.SaveConfig(config);
                        }

                        if (owner.IsDisposed) return;

                        if (CompareVersions(info.CleanVersion, AppMeta.Version) > 0)
                        {
                            if (onStatus != null) onStatus("发现新版本 " + info.TagName + "（来源：" + info.Channel + "）");
                            ShowUpdateAvailableDialog(owner, config, info);
                        }
                        else
                        {
                            if (onStatus != null) onStatus(string.Format("当前已是最新版本 v{0}（GitHub 最新 {1}）", AppMeta.Version, info.TagName));
                            ShowUpToDateDialog(owner, config, repo, info);
                        }
                        return;
                    }
                    catch (Exception ex)
                    {
                        if (owner.IsDisposed) return;
                        if (onStatus != null) onStatus("检查更新失败：" + ex.Message);
                        wantRetry = ShowUpdateErrorDialog(owner, config, repo, ex.Message);
                    }

                    if (!wantRetry) return;
                }
            }
            finally
            {
                if (triggerButton != null && !triggerButton.IsDisposed)
                {
                    triggerButton.Text = origBtnText;
                    triggerButton.Enabled = true;
                }
            }
        }

        static void ShowUpToDateDialog(Form owner, PushConfig config, string repo, ReleaseInfo info)
        {
            using (var fontBase = new Font("Microsoft YaHei UI", 9.5f))
            using (var fontBold = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold))
            using (var dlg = new Form())
            {
                dlg.AutoScaleMode = AutoScaleMode.None;
                dlg.Text = "检查更新";
                dlg.Size = UiScale.Sz(480, 250);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.Font = fontBase;
                dlg.Padding = UiScale.P(18, 16, 18, 14);
                try { dlg.Icon = owner.Icon; } catch { }

                var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                var lblHead = new Label
                {
                    AutoSize = true,
                    Font = fontBold,
                    Tag = "primary",
                    Text = "✓ 当前已是最新版本（v" + AppMeta.Version + "）",
                    Margin = UiScale.P(0, 0, 0, 8)
                };

                var lblDetail = new Label
                {
                    AutoSize = true,
                    Tag = "muted",
                    Text = string.Format("GitHub 最新版本：{0}（通过 {1} 获取）\r\n公开仓库：https://github.com/{2}",
                        info != null ? info.TagName : ("v" + AppMeta.Version),
                        info != null && !string.IsNullOrEmpty(info.Channel) ? info.Channel : "GitHub",
                        repo),
                    Margin = UiScale.P(0, 0, 0, 12)
                };

                var chkAuto = new CheckBox
                {
                    Text = "启动时自动静默检查新版本（每 12 小时一次）",
                    AutoSize = true,
                    Checked = config == null || config.autoCheckUpdate,
                    Margin = UiScale.P(0, 4, 0, 8)
                };
                chkAuto.CheckedChanged += (s, e) =>
                {
                    if (config != null)
                    {
                        config.autoCheckUpdate = chkAuto.Checked;
                        Storage.SaveConfig(config);
                    }
                };

                var btnRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false };
                var btnOk = AppTheme.MakeDialogButton("确定", "primary");
                btnOk.Click += (s, e) => dlg.Close();

                var btnWeb = AppTheme.MakeDialogButton("打开发布页", "card");
                btnWeb.Click += (s, e) =>
                {
                    string url = (info != null && !string.IsNullOrEmpty(info.HtmlUrl))
                        ? info.HtmlUrl
                        : ("https://github.com/" + repo + "/releases");
                    Program.OpenUrlWithBrowser(url, config);
                };

                btnRow.Controls.Add(btnOk);
                btnRow.Controls.Add(btnWeb);

                tbl.Controls.Add(lblHead, 0, 0);
                tbl.Controls.Add(lblDetail, 0, 1);
                tbl.Controls.Add(chkAuto, 0, 2);
                tbl.Controls.Add(btnRow, 0, 3);
                dlg.Controls.Add(tbl);

                AppTheme.ApplyToForm(dlg);
                dlg.ShowDialog(owner);
            }
        }

        static bool ShowUpdateErrorDialog(Form owner, PushConfig config, string repo, string errMsg)
        {
            bool wantRetry = false;
            using (var fontBase = new Font("Microsoft YaHei UI", 9.5f))
            using (var dlg = new Form())
            {
                dlg.AutoScaleMode = AutoScaleMode.None;
                dlg.Text = "检查更新失败";
                dlg.Size = UiScale.Sz(500, 240);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.Font = fontBase;
                dlg.Padding = UiScale.P(18, 16, 18, 14);
                try { dlg.Icon = owner.Icon; } catch { }

                var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
                tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                var lblMsg = new Label
                {
                    Dock = DockStyle.Fill,
                    Tag = "primary",
                    Text = "无法连接 GitHub 获取最新版本信息：\r\n" + (errMsg ?? "网络异常") + "\r\n\r\n请确认当前网络可访问 github.com 后重试，或直接打开浏览器查看发布页。"
                };

                var btnRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false, Margin = UiScale.P(0, 10, 0, 0) };
                var btnRetry = AppTheme.MakeDialogButton("重试", "primary");
                btnRetry.Click += (s, e) => { wantRetry = true; dlg.Close(); };

                var btnWeb = AppTheme.MakeDialogButton("浏览器打开发布页", "card");
                btnWeb.Click += (s, e) => Program.OpenUrlWithBrowser("https://github.com/" + repo + "/releases/latest", config);

                var btnClose = AppTheme.MakeDialogButton("关闭", "neutral");
                btnClose.Click += (s, e) => dlg.Close();

                btnRow.Controls.Add(btnRetry);
                btnRow.Controls.Add(btnWeb);
                btnRow.Controls.Add(btnClose);

                tbl.Controls.Add(lblMsg, 0, 0);
                tbl.Controls.Add(btnRow, 0, 2);
                dlg.Controls.Add(tbl);

                AppTheme.ApplyToForm(dlg);
                dlg.ShowDialog(owner);
            }
            return wantRetry;
        }

        public static void ShowUpdateAvailableDialog(Form owner, PushConfig config, ReleaseInfo info)
        {
            if (owner == null || owner.IsDisposed || info == null) return;
            string sizeStr = info.AssetSize > 0
                ? string.Format("（约 {0:0.00} MB）", info.AssetSize / (1024.0 * 1024.0))
                : "";
            string notes = !string.IsNullOrWhiteSpace(info.Body)
                ? info.Body.Replace("\r\n", "\n").Replace("\n", "\r\n")
                : "包含最新功能优化与问题修复，建议立即升级。";

            bool startDownload = false;
            using (var fontBase = new Font("Microsoft YaHei UI", 9.5f))
            using (var fontHead = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold))
            using (var dlg = new Form())
            {
                dlg.AutoScaleMode = AutoScaleMode.None;
                dlg.Text = "发现新版本 " + info.TagName;
                dlg.Size = UiScale.Sz(560, 440);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.Font = fontBase;
                dlg.Padding = UiScale.P(16, 14, 16, 14);
                try { dlg.Icon = owner.Icon; } catch { }

                var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                var lblHead = new Label
                {
                    AutoSize = true,
                    Tag = "primary",
                    Font = fontHead,
                    Text = string.Format("当前版本：v{0}   →   最新版本：{1} {2}", AppMeta.Version, info.TagName, sizeStr),
                    Margin = UiScale.P(0, 0, 0, 6)
                };

                var lblAsset = new Label
                {
                    AutoSize = true,
                    Tag = "muted",
                    Text = !string.IsNullOrEmpty(info.AssetName)
                        ? string.Format("安装包：{0}（公开直链，无需密钥）", info.AssetName)
                        : "未检测到 Windows .exe 资产，可前往 GitHub Release 手动下载。",
                    Margin = UiScale.P(0, 0, 0, 8)
                };

                var txtNotes = new TextBox
                {
                    Dock = DockStyle.Fill,
                    Multiline = true,
                    ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical,
                    Text = notes,
                    Margin = UiScale.P(0, 0, 0, 8)
                };

                var chkAuto = new CheckBox
                {
                    Text = "启动时自动静默检查新版本",
                    AutoSize = true,
                    Checked = config == null || config.autoCheckUpdate,
                    Margin = UiScale.P(0, 2, 0, 8)
                };
                chkAuto.CheckedChanged += (s, e) =>
                {
                    if (config != null)
                    {
                        config.autoCheckUpdate = chkAuto.Checked;
                        Storage.SaveConfig(config);
                    }
                };

                var btnRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false };
                var btnLater = AppTheme.MakeDialogButton("稍后再说", "neutral");
                btnLater.Click += (s, e) => dlg.Close();

                var btnWeb = AppTheme.MakeDialogButton("浏览器查看 Release", "card");
                btnWeb.Click += (s, e) => Program.OpenUrlWithBrowser(info.HtmlUrl, config);

                bool canDirectDownload = !string.IsNullOrEmpty(info.AssetDownloadUrl);
                var btnDl = AppTheme.MakeDialogButton("立即下载并自动更新", "primary");
                btnDl.Enabled = canDirectDownload;
                btnDl.Click += (s, e) => { startDownload = true; dlg.Close(); };

                btnRow.Controls.Add(btnDl);
                btnRow.Controls.Add(btnWeb);
                btnRow.Controls.Add(btnLater);

                tbl.Controls.Add(lblHead, 0, 0);
                tbl.Controls.Add(lblAsset, 0, 1);
                tbl.Controls.Add(txtNotes, 0, 2);
                tbl.Controls.Add(chkAuto, 0, 3);
                tbl.Controls.Add(btnRow, 0, 4);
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

            using (var fontBase = new Font("Microsoft YaHei UI", 9.5f))
            using (var dlg = new Form())
            {
                dlg.AutoScaleMode = AutoScaleMode.None;
                dlg.Text = "正在下载更新 " + info.TagName;
                dlg.Size = UiScale.Sz(500, 195);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.ControlBox = false;
                dlg.Font = fontBase;
                dlg.Padding = UiScale.P(18, 16, 18, 14);
                try { dlg.Icon = owner.Icon; } catch { }

                var lblProgress = new Label
                {
                    Dock = DockStyle.Top,
                    Height = UiScale.S(36),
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
                    Height = UiScale.S(42),
                    Padding = UiScale.P(0, 8, 0, 0)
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

                            long expectedBytes = DownloadPublicAssetWithRetry(info, targetFile, cts.Token, (readBytes, totalBytes, bytesPerSec) =>
                            {
                                if (dlg.IsDisposed || !dlg.IsHandleCreated) return;
                                try
                                {
                                    dlg.BeginInvoke((Action)(() =>
                                    {
                                        if (dlg.IsDisposed) return;
                                        string speedStr = FormatSpeed(bytesPerSec);
                                        if (totalBytes > 0)
                                        {
                                            int pct = (int)Math.Min(100L, (readBytes * 100L) / totalBytes);
                                            if (pb.Style != ProgressBarStyle.Continuous) pb.Style = ProgressBarStyle.Continuous;
                                            pb.Value = pct;
                                            lblProgress.Text = string.Format("已下载 {0}%（{1:0.00} MB / {2:0.00} MB · {3}）",
                                                pct, readBytes / (1024.0 * 1024.0), totalBytes / (1024.0 * 1024.0), speedStr);
                                        }
                                        else
                                        {
                                            lblProgress.Text = string.Format("已下载 {0:0.00} MB（{1}）...",
                                                readBytes / (1024.0 * 1024.0), speedStr);
                                        }
                                    }));
                                }
                                catch { }
                            });

                            ValidateDownloadedExe(targetFile, expectedBytes);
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
                var r = MessageBox.Show(owner,
                    "下载更新失败：\n" + (errorMsg ?? "未知错误") + "\n\n是否使用浏览器打开 GitHub Release 页面手动下载？",
                    "更新失败",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Error);
                if (r == DialogResult.Yes && !string.IsNullOrEmpty(info.HtmlUrl))
                {
                    Program.OpenUrlWithBrowser(info.HtmlUrl, config);
                }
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

        static string FormatSpeed(double bytesPerSec)
        {
            if (bytesPerSec <= 0) return "连接中";
            if (bytesPerSec >= 1024.0 * 1024.0) return string.Format("{0:0.0} MB/s", bytesPerSec / (1024.0 * 1024.0));
            return string.Format("{0:0} KB/s", bytesPerSec / 1024.0);
        }

        static long DownloadPublicAssetWithRetry(ReleaseInfo info, string destPath, CancellationToken ct, Action<long, long, double> onProgress)
        {
            if (info == null || string.IsNullOrWhiteSpace(info.AssetDownloadUrl))
                throw new InvalidOperationException("未找到可用的公开安装包下载地址。");

            Exception lastErr = null;
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    return StreamDownloadToFile(info.AssetDownloadUrl, info.AssetSize, destPath, ct, onProgress);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    lastErr = ex;
                    if (attempt < 2)
                    {
                        try { Thread.Sleep(700); } catch { }
                    }
                }
            }
            throw lastErr ?? new InvalidOperationException("下载失败");
        }

        static long StreamDownloadToFile(string url, long expectedSize, string destPath, CancellationToken ct, Action<long, long, double> onProgress)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            HttpHelper.ApplyNetworkTuning(req);
            req.Method = "GET";
            req.Timeout = 20000;
            req.ReadWriteTimeout = 30000;
            req.AllowAutoRedirect = true;
            req.UserAgent = "JableTracker-Windows/" + AppMeta.Version;

            using (ct.Register(() => { try { req.Abort(); } catch { } }))
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                int sc = (int)resp.StatusCode;
                if (sc < 200 || sc >= 300)
                    throw new InvalidOperationException("下载失败（HTTP " + sc + "）");
                long total = resp.ContentLength > 0 ? resp.ContentLength : expectedSize;
                CopyStreamToFile(resp.GetResponseStream(), total, destPath, ct, onProgress);
                return total;
            }
        }

        static void CopyStreamToFile(Stream src, long totalBytes, string destPath, CancellationToken ct, Action<long, long, double> onProgress)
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
                        long elapsedMs = sw.ElapsedMilliseconds;
                        if (onProgress != null && (elapsedMs - lastUiMs) >= 120)
                        {
                            lastUiMs = elapsedMs;
                            double speed = elapsedMs > 50 ? (readTotal * 1000.0 / elapsedMs) : 0;
                            onProgress(readTotal, totalBytes, speed);
                        }
                    }
                    fs.Flush(true);
                    if (onProgress != null)
                    {
                        double finalSpeed = sw.ElapsedMilliseconds > 0 ? (readTotal * 1000.0 / sw.ElapsedMilliseconds) : 0;
                        onProgress(readTotal, totalBytes, finalSpeed);
                    }
                }
            }
            catch
            {
                try { if (File.Exists(destPath)) File.Delete(destPath); } catch { }
                throw;
            }
        }

        static void ValidateDownloadedExe(string path, long expectedBytes)
        {
            if (!File.Exists(path)) throw new InvalidDataException("下载文件不存在。");
            var fi = new FileInfo(path);
            if (fi.Length < 65536)
                throw new InvalidDataException("下载的文件体积异常过小（" + fi.Length + " 字节），可能不是有效的可执行文件。");
            if (expectedBytes > 0 && fi.Length != expectedBytes)
                throw new InvalidDataException(string.Format("下载文件不完整（预期 {0} 字节，实际 {1} 字节），已取消安装。", expectedBytes, fi.Length));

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

            var lines = new[]
            {
                "@echo off",
                "chcp 65001 >nul",
                "set \"TARGET=" + currentExe + "\"",
                "set \"BACKUP=" + backupExe + "\"",
                "set \"NEWFILE=" + newExePath + "\"",
                "set /a TRIES=0",
                ":WAITLOOP",
                "tasklist /FI \"PID eq " + pid + "\" 2>nul | find \"" + pid + "\" >nul",
                "if %errorlevel%==0 (",
                "  set /a TRIES+=1",
                "  if %TRIES% GEQ 60 goto SWAP",
                "  ping -n 2 127.0.0.1 >nul",
                "  goto WAITLOOP",
                ")",
                ":SWAP",
                "ping -n 2 127.0.0.1 >nul",
                "if exist \"%BACKUP%\" del /f /q \"%BACKUP%\" >nul 2>&1",
                "move /y \"%TARGET%\" \"%BACKUP%\" >nul 2>&1",
                "if errorlevel 1 goto LAUNCH_FALLBACK",
                "move /y \"%NEWFILE%\" \"%TARGET%\" >nul 2>&1",
                "if errorlevel 1 (",
                "  move /y \"%BACKUP%\" \"%TARGET%\" >nul 2>&1",
                "  goto LAUNCH_FALLBACK",
                ")",
                "del /f /q \"%BACKUP%\" >nul 2>&1",
                "start \"\" \"%TARGET%\"",
                "goto CLEANUP",
                ":LAUNCH_FALLBACK",
                "start \"\" \"%TARGET%\"",
                ":CLEANUP",
                "del /f /q \"%~f0\" >nul 2>&1"
            };
            File.WriteAllText(scriptPath, string.Join("\r\n", lines) + "\r\n", new UTF8Encoding(false));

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
