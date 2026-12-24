using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace JableTop20Tracker
{
    public class ActressInfo
    {
        public int rank { get; set; }
        public string name { get; set; }
        public string jpName { get; set; }
        public string modelUrl { get; set; }
    }

    public class WatchlistData
    {
        public string generatedAt { get; set; }
        public List<ActressInfo> top20 { get; set; }
        public List<string> seenVideoCodes { get; set; }
    }

    public class PushConfig
    {
        public string channel { get; set; } // "none", "pushplus", "serverchan", "wecom"
        public string tokenOrUrl { get; set; }
        public bool autoMarkSeen { get; set; }
        public bool includeUpcoming { get; set; }
        public bool onlyJableMatched { get; set; }
        public bool translateToZh { get; set; }
        public string searchApiProvider { get; set; } // "auto", "serper", "brave"
        public string searchApiKey { get; set; }
        public int maxPerActress { get; set; }

        public PushConfig()
        {
            channel = "none";
            tokenOrUrl = "";
            autoMarkSeen = false;
            includeUpcoming = true;
            onlyJableMatched = true;
            translateToZh = true;
            searchApiProvider = "auto";
            searchApiKey = "";
            maxPerActress = 8;
        }
    }

    public class VideoItem
    {
        public int ActressRank { get; set; }
        public string ActressName { get; set; }
        public string ActressJpName { get; set; }
        public string Code { get; set; }
        public string Title { get; set; }
        public string TitleZh { get; set; }
        public string JableTitle { get; set; }
        public string JableSnippet { get; set; }
        public string IntroJp { get; set; }
        public string IntroZh { get; set; }
        public string Studio { get; set; }
        public string Duration { get; set; }
        public string StatusTag { get; set; } // "新作", "预约", "近期"
        public string ReleaseDate { get; set; }
        public string Source { get; set; }
        public string DetailUrl { get; set; }
        public string CoverUrl { get; set; }
        public string MatchedJableUrl { get; set; }
        public bool JableMatched { get; set; }
        public string JableMatchState { get; set; } // "pending", "matched", "not_found", "error"
        public bool HasChineseSub { get; set; }
        public bool IsNew { get; set; }

        public string JableUrl
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(MatchedJableUrl))
                    return MatchedJableUrl;
                return "https://jable.tv/videos/" + (Code ?? "").ToLowerInvariant() + "/";
            }
        }

        public string DisplayTitle
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(TitleZh)) return TitleZh;
                if (!string.IsNullOrWhiteSpace(JableTitle)) return JableTitle;
                return Title ?? "";
            }
        }

        public string DisplayIntro
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(IntroZh)) return IntroZh;
                if (!string.IsNullOrWhiteSpace(JableSnippet)) return JableSnippet;
                return "";
            }
        }
    }

    public class VideoCacheEntry
    {
        public string code { get; set; }
        public string state { get; set; } // "matched", "not_found"
        public string jableUrl { get; set; }
        public bool hasChineseSub { get; set; }
        public string jableTitle { get; set; }
        public string jableSnippet { get; set; }
        public string introJp { get; set; }
        public string studio { get; set; }
        public string duration { get; set; }
        public string titleZh { get; set; }
        public string introZh { get; set; }
        public string checkedAtUtc { get; set; }
    }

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

        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = 32;
            ServicePointManager.Expect100Continue = false;

            bool silent = args != null && args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase));
            bool cli = args != null && args.Any(a => a.Equals("--cli", StringComparison.OrdinalIgnoreCase));

            EnsureDefaultFiles();

            if (silent || cli)
            {
                RunSilentMode(cli);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }

        public static WatchlistData CreateDefaultWatchlist()
        {
            return new WatchlistData
            {
                generatedAt = DateTime.UtcNow.ToString("o"),
                top20 = new List<ActressInfo>
                {
                    new ActressInfo { rank = 1, name = "濑户环奈", jpName = "瀬戸環奈", modelUrl = "-" },
                    new ActressInfo { rank = 2, name = "河北彩伽", jpName = "河北彩伽", modelUrl = "-" },
                    new ActressInfo { rank = 3, name = "石川澪", jpName = "石川澪", modelUrl = "-" },
                    new ActressInfo { rank = 4, name = "樱空桃", jpName = "桜空もも", modelUrl = "-" },
                    new ActressInfo { rank = 5, name = "凪光", jpName = "凪ひかる", modelUrl = "-" },
                    new ActressInfo { rank = 6, name = "松本一香", jpName = "松本いちか", modelUrl = "-" },
                    new ActressInfo { rank = 7, name = "弥生美月", jpName = "弥生みづき", modelUrl = "-" },
                    new ActressInfo { rank = 8, name = "美园和花", jpName = "美園和花", modelUrl = "-" },
                    new ActressInfo { rank = 9, name = "五日市芽依", jpName = "五日市芽依", modelUrl = "-" },
                    new ActressInfo { rank = 10, name = "明里䌷", jpName = "明里つむぎ", modelUrl = "-" },
                    new ActressInfo { rank = 11, name = "伊藤舞雪", jpName = "伊藤舞雪", modelUrl = "-" },
                    new ActressInfo { rank = 12, name = "枫富爱", jpName = "楓ふうあ", modelUrl = "-" },
                    new ActressInfo { rank = 13, name = "小宵虎南", jpName = "小宵こなん", modelUrl = "-" },
                    new ActressInfo { rank = 14, name = "凉森玲梦", jpName = "涼森れむ", modelUrl = "-" },
                    new ActressInfo { rank = 15, name = "八木奈奈", jpName = "八木奈々", modelUrl = "-" },
                    new ActressInfo { rank = 16, name = "七森莉莉", jpName = "七ツ森りり", modelUrl = "-" },
                    new ActressInfo { rank = 17, name = "宫下玲奈", jpName = "宮下玲奈", modelUrl = "-" },
                    new ActressInfo { rank = 18, name = "未步奈奈", jpName = "未歩なな", modelUrl = "-" },
                    new ActressInfo { rank = 19, name = "田野忧", jpName = "田野憂", modelUrl = "-" },
                    new ActressInfo { rank = 20, name = "金松季步", jpName = "金松季歩", modelUrl = "-" }
                },
                seenVideoCodes = new List<string>()
            };
        }

        public static void EnsureDefaultFiles()
        {
            if (!File.Exists(WatchlistPath))
            {
                SaveWatchlist(CreateDefaultWatchlist());
            }
            if (!File.Exists(ConfigPath))
            {
                SaveConfig(new PushConfig());
            }
        }

        public static WatchlistData LoadWatchlist()
        {
            var js = new JavaScriptSerializer { MaxJsonLength = 10 * 1024 * 1024 };
            var json = File.ReadAllText(WatchlistPath, Encoding.UTF8);
            var data = js.Deserialize<WatchlistData>(json) ?? CreateDefaultWatchlist();
            if (data.top20 == null) data.top20 = new List<ActressInfo>();
            if (data.seenVideoCodes == null) data.seenVideoCodes = new List<string>();
            return data;
        }

        public static void SaveWatchlist(WatchlistData data)
        {
            // Preserve extra fields in existing watchlist.json if present
            var js = new JavaScriptSerializer { MaxJsonLength = 10 * 1024 * 1024 };
            Dictionary<string, object> raw = null;
            if (File.Exists(WatchlistPath))
            {
                try { raw = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(WatchlistPath, Encoding.UTF8)); }
                catch { raw = null; }
            }
            if (raw == null) raw = new Dictionary<string, object>();
            raw["generatedAt"] = data.generatedAt ?? DateTime.UtcNow.ToString("o");
            // Re-number ranks 1..N and always persist updated actress list
            var listToSave = new List<ActressInfo>();
            if (data.top20 != null)
            {
                for (int i = 0; i < data.top20.Count; i++)
                {
                    var a = data.top20[i];
                    listToSave.Add(new ActressInfo
                    {
                        rank = i + 1,
                        name = (a.name ?? "").Trim(),
                        jpName = string.IsNullOrWhiteSpace(a.jpName) ? (a.name ?? "").Trim() : a.jpName.Trim(),
                        modelUrl = string.IsNullOrWhiteSpace(a.modelUrl) ? "-" : a.modelUrl.Trim()
                    });
                }
            }
            data.top20 = listToSave;
            raw["top20"] = listToSave;
            raw["seenVideoCodes"] = data.seenVideoCodes
                .Select(c => (c ?? "").Trim().ToUpperInvariant())
                .Where(c => c.Length > 0)
                .Distinct()
                .OrderBy(c => c, StringComparer.Ordinal)
                .ToList();
            File.WriteAllText(WatchlistPath, FormatJson(js.Serialize(raw)), new UTF8Encoding(false));
        }

        public static PushConfig LoadConfig()
        {
            try
            {
                var js = new JavaScriptSerializer();
                var cfg = js.Deserialize<PushConfig>(File.ReadAllText(ConfigPath, Encoding.UTF8));
                if (cfg != null)
                {
                    if (cfg.maxPerActress <= 0) cfg.maxPerActress = 8;
                    return cfg;
                }
            }
            catch { }
            return new PushConfig();
        }

        public static void SaveConfig(PushConfig cfg)
        {
            var js = new JavaScriptSerializer();
            File.WriteAllText(ConfigPath, FormatJson(js.Serialize(cfg)), new UTF8Encoding(false));
        }

        public static string FormatJson(string json)
        {
            var sb = new StringBuilder();
            int indent = 0;
            bool inString = false;
            bool escaped = false;
            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (escaped)
                {
                    sb.Append(ch);
                    escaped = false;
                    continue;
                }
                if (ch == '\\' && inString)
                {
                    sb.Append(ch);
                    escaped = true;
                    continue;
                }
                if (ch == '"')
                {
                    inString = !inString;
                    sb.Append(ch);
                    continue;
                }
                if (!inString)
                {
                    if (ch == '{' || ch == '[')
                    {
                        sb.Append(ch);
                        sb.AppendLine();
                        indent++;
                        sb.Append(new string(' ', indent * 2));
                    }
                    else if (ch == '}' || ch == ']')
                    {
                        sb.AppendLine();
                        indent = Math.Max(0, indent - 1);
                        sb.Append(new string(' ', indent * 2));
                        sb.Append(ch);
                    }
                    else if (ch == ',')
                    {
                        sb.Append(ch);
                        sb.AppendLine();
                        sb.Append(new string(' ', indent * 2));
                    }
                    else if (ch == ':')
                    {
                        sb.Append(": ");
                    }
                    else if (!char.IsWhiteSpace(ch))
                    {
                        sb.Append(ch);
                    }
                }
                else
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }

        static void RunSilentMode(bool consoleOut)
        {
            var logs = new List<string>();
            logs.Add("[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] 开始后台检查女优新片...");
            try
            {
                var wl = LoadWatchlist();
                var cfg = LoadConfig();
                var items = Fetcher.FetchAll(wl, cfg, null, msg => logs.Add(msg));
                var newOnly = items.Where(x => x.IsNew).ToList();
                var verifyStats = JableMatcher.VerifyAll(newOnly, cfg, wl, null, msg => logs.Add(msg), false, null);
                logs.Add(string.Format("Jable 索引核验完成（引擎：{0}）：新片候选 {1} 部，命中 {2} 部，未收录 {3} 部，失败 {4} 部。",
                    verifyStats.ActiveEngine ?? "无", newOnly.Count, verifyStats.MatchedCount, verifyStats.NotFoundCount, verifyStats.ErrorCount));
                if (!string.IsNullOrWhiteSpace(verifyStats.DiagnosticSummary))
                    logs.Add("引擎诊断：\n" + verifyStats.DiagnosticSummary);

                var candidates = newOnly.Where(x => !cfg.onlyJableMatched || x.JableMatched).ToList();
                if (candidates.Count > 0 && cfg.translateToZh)
                {
                    VideoEnricher.BatchTranslateTitles(candidates, msg => logs.Add(msg));
                    VideoEnricher.EnrichAndTranslateAll(candidates, false, true, null, msg => logs.Add(msg));
                }

                logs.Add(string.Format("扫描完成：共抓取 {0} 条近期作品，符合条件未看新片 {1} 条（仅 Jable 已收录={2}）。",
                    items.Count, candidates.Count, cfg.onlyJableMatched));

                if (candidates.Count > 0)
                {
                    ReportGenerator.GenerateHtml(candidates, items.Count, ReportPath);
                    foreach (var it in candidates)
                    {
                        if (!wl.seenVideoCodes.Contains(it.Code, StringComparer.OrdinalIgnoreCase))
                            wl.seenVideoCodes.Add(it.Code);
                    }
                    SaveWatchlist(wl);

                    if (!string.IsNullOrWhiteSpace(cfg.tokenOrUrl) && cfg.channel != "none")
                    {
                        string pushRes = Pusher.Push(cfg, candidates);
                        logs.Add("外部推送结果：" + pushRes);
                    }

                    if (!consoleOut)
                    {
                        ShowTrayNotification(
                            string.Format("发现 {0} 部 Jable 已收录新片！", candidates.Count),
                            string.Join("、", candidates.Take(5).Select(x => x.ActressName + " " + x.Code)) + (candidates.Count > 5 ? " 等" : "")
                        );
                    }
                }
            }
            catch (Exception ex)
            {
                logs.Add("运行异常：" + ex.Message);
            }

            File.WriteAllLines(LogPath, logs, new UTF8Encoding(false));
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

    static class Fetcher
    {
        static readonly Regex RxLi = new Regex(@"<li\b[^>]*>[\s\S]*?</li>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxCid = new Regex(@"cid=([a-z0-9_]+)/", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxDmmTxt = new Regex(@"<span\s+class=""txt""[^>]*>([\s\S]*?)</span>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxImgAlt = new Regex(@"<img[^>]+alt=""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxImgSrc = new Regex(@"<img[^>]+src=""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxSublink = new Regex(@"<p\s+class=""sublink""[^>]*>([\s\S]*?)</p>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxReleaseDate = new Regex(@"発売日[：:]\s*(\d{4}/\d{2}/\d{2})", RegexOptions.Compiled);
        static readonly Regex RxAvWikiArticle = new Regex(@"<article[^>]*archive-list[\s\S]*?</article\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxAvWikiActress = new Regex(@"<li\s+class=""actress-name""[^>]*>([\s\S]*?)</li>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxAvWikiCode = new Regex(@"<i\s+class=""fa fa-circle-o""[^>]*></i>\s*([A-Z0-9-]{4,20})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxAvWikiDataSrc = new Regex(@"data-src=""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxAvWikiReadMore = new Regex(@"<div\s+class=""read-more""[^>]*><a[^>]+href=""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxHtmlTag = new Regex(@"<[^>]+>", RegexOptions.Compiled);

        // Normalize DMM cid (e.g., tkjur948, k9snos497, 9snos525, 118abf346, 1start665, h_1133sods00099 -> JUR-948 / SNOS-497 / ABF-346 / START-665 / SODS-099)
        static readonly Regex RxCidNorm = new Regex(@"^(?:[a-z]_\d+|tk|k\d+|\d+)?([a-z]{2,6})0*(\d{3,4})(?:[a-z]{1,2})?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        // Filter out non-standard VR / omnibus / merch codes if desired? Keep VR labeled or include all credited works.

        public static string HttpGetWithMeta(string url, string cookie, int timeoutMs, out string finalHost, out int statusCode)
        {
            finalHost = "";
            statusCode = 0;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.KeepAlive = true;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
            req.Accept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";
            req.Headers.Add("Accept-Language", "zh-CN,zh;q=0.9,ja;q=0.8,en;q=0.7");
            if (!string.IsNullOrEmpty(cookie)) req.Headers.Add("Cookie", cookie);

            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                statusCode = (int)resp.StatusCode;
                finalHost = resp.ResponseUri != null ? resp.ResponseUri.Host : "";
                using (var stream = resp.GetResponseStream())
                using (var sr = new StreamReader(stream, Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
        }

        public static string HttpPostForm(string url, string formBody, string cookie, int timeoutMs, out string finalHost, out int statusCode)
        {
            finalHost = "";
            statusCode = 0;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.KeepAlive = true;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
            req.ContentType = "application/x-www-form-urlencoded; charset=utf-8";
            req.Accept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";
            if (!string.IsNullOrEmpty(cookie)) req.Headers.Add("Cookie", cookie);
            byte[] bytes = Encoding.UTF8.GetBytes(formBody ?? "");
            req.ContentLength = bytes.Length;
            using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                statusCode = (int)resp.StatusCode;
                finalHost = resp.ResponseUri != null ? resp.ResponseUri.Host : "";
                using (var stream = resp.GetResponseStream())
                using (var sr = new StreamReader(stream, Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
        }

        public static string HttpGet(string url, string cookie)
        {
            return HttpGet(url, cookie, 6500);
        }

        public static string HttpGet(string url, string cookie, int timeoutMs)
        {
            string h;
            int sc;
            return HttpGetWithMeta(url, cookie, timeoutMs, out h, out sc);
        }

        public static string CleanText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = RxHtmlTag.Replace(s, " ");
            s = WebUtility.HtmlDecode(s);
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s;
        }

        static string NormalizeCid(string cid)
        {
            if (string.IsNullOrEmpty(cid)) return null;
            var m = RxCidNorm.Match(cid.Trim().ToLowerInvariant());
            if (!m.Success) return null;
            string prefix = m.Groups[1].Value.ToUpperInvariant();
            string num = m.Groups[2].Value;
            // Skip known calendar/book/goods prefixes
            if (prefix == "CL" || prefix == "BK" || prefix == "BOD") return null;
            return prefix + "-" + num;
        }

        static bool ActressMatches(string haystack, ActressInfo a)
        {
            if (string.IsNullOrEmpty(haystack)) return false;
            if (!string.IsNullOrEmpty(a.jpName) && haystack.IndexOf(a.jpName, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(a.name))
            {
                var baseName = a.name.Split(' ')[0].Trim();
                if (baseName.Length >= 2 && haystack.IndexOf(baseName, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            // Handle 橋本ありな / 新ありな alias
            if (a.jpName == "橋本ありな" && haystack.IndexOf("新ありな", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static List<VideoItem> FetchForActress(ActressInfo actress, HashSet<string> seenSet, PushConfig cfg, Action<string> log)
        {
            var byCode = new Dictionary<string, VideoItem>(StringComparer.OrdinalIgnoreCase);
            string queryName = string.IsNullOrWhiteSpace(actress.jpName) ? actress.name : actress.jpName;

            // Fetch DMM and AV-Wiki concurrently (instead of serially) to cut Stage 1 latency in half
            string dmmHtml = null;
            string avwHtml = null;
            string dmmUrl = "https://www.dmm.co.jp/mono/dvd/-/search/=/searchstr=" + Uri.EscapeDataString(queryName) + "/sort=date/";
            string avwUrl = "https://av-wiki.net/?s=" + Uri.EscapeDataString(queryName);

            var tDmm = Task.Run(() =>
            {
                try { dmmHtml = HttpGet(dmmUrl, "age_check_done=1", 5500); }
                catch (Exception ex) { if (log != null) log(string.Format("[{0}] DMM 查询失败: {1}", actress.name, ex.Message)); }
            });
            var tAvw = Task.Run(() =>
            {
                try { avwHtml = HttpGet(avwUrl, "", 3500); }
                catch (Exception ex) { if (log != null) log(string.Format("[{0}] AV-Wiki 查询失败: {1}", actress.name, ex.Message)); }
            });
            Task.WaitAll(tDmm, tAvw);

            // Source 1: DMM Official DVD Catalog (sorted by date)
            if (!string.IsNullOrEmpty(dmmHtml))
            {
                int added = 0;
                foreach (Match liM in RxLi.Matches(dmmHtml))
                {
                    if (added >= cfg.maxPerActress * 2) break;
                    string li = liM.Value;
                    var cidM = RxCid.Match(li);
                    if (!cidM.Success) continue;

                    string rawCid = cidM.Groups[1].Value;
                    string code = NormalizeCid(rawCid);
                    if (code == null) continue;

                    // Verify actress appears in sublink or title (filters out unrelated compilations)
                    string sublink = "";
                    var subM = RxSublink.Match(li);
                    if (subM.Success) sublink = CleanText(subM.Groups[1].Value);

                    string title = "";
                    var txtM = RxDmmTxt.Match(li);
                    if (txtM.Success) title = CleanText(txtM.Groups[1].Value);
                    if (string.IsNullOrEmpty(title))
                    {
                        var altM = RxImgAlt.Match(li);
                        if (altM.Success) title = CleanText(altM.Groups[1].Value);
                    }

                    if (!ActressMatches(sublink, actress) && !ActressMatches(title, actress)) continue;

                    bool isReserve = li.IndexOf("statusbox-st-reserve", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool isNewBadge = li.IndexOf("ico-st-new", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (isReserve && !cfg.includeUpcoming) continue;

                    string relDate = "";
                    var rdM = RxReleaseDate.Match(li);
                    if (rdM.Success) relDate = rdM.Groups[1].Value;

                    string cover = "";
                    var imgM = RxImgSrc.Match(li);
                    if (imgM.Success)
                    {
                        cover = imgM.Groups[1].Value;
                        if (cover.StartsWith("//")) cover = "https:" + cover;
                    }

                    // Prefer standard edition over tk/k9/9 limited FANZA bonus sets when same code appears twice
                    bool isLimitedDup = rawCid.StartsWith("tk", StringComparison.OrdinalIgnoreCase)
                        || rawCid.StartsWith("k9", StringComparison.OrdinalIgnoreCase)
                        || rawCid.StartsWith("9", StringComparison.OrdinalIgnoreCase);
                    if (byCode.ContainsKey(code))
                    {
                        if (!isLimitedDup)
                        {
                            if (!string.IsNullOrEmpty(title)) byCode[code].Title = title;
                            if (!string.IsNullOrEmpty(relDate)) byCode[code].ReleaseDate = relDate;
                            byCode[code].DetailUrl = "https://www.dmm.co.jp/mono/dvd/-/detail/=/cid=" + rawCid + "/";
                        }
                        continue;
                    }

                    byCode[code] = new VideoItem
                    {
                        ActressRank = actress.rank,
                        ActressName = actress.name,
                        ActressJpName = queryName,
                        Code = code,
                        Title = title,
                        StatusTag = isReserve ? "预约" : (isNewBadge ? "新作" : "近期"),
                        ReleaseDate = string.IsNullOrEmpty(relDate) ? (isNewBadge ? "最新发售" : "-") : relDate,
                        Source = "DMM",
                        DetailUrl = "https://www.dmm.co.jp/mono/dvd/-/detail/=/cid=" + rawCid + "/",
                        CoverUrl = cover,
                        IsNew = !seenSet.Contains(code)
                    };
                    added++;
                }
            }

            // Source 2: AV-Wiki (great for digital releases & clean codes)
            if (!string.IsNullOrEmpty(avwHtml))
            {
                int added = 0;
                foreach (Match artM in RxAvWikiArticle.Matches(avwHtml))
                {
                    if (added >= cfg.maxPerActress) break;
                    string art = artM.Value;

                    var codeM = RxAvWikiCode.Match(art);
                    if (!codeM.Success) continue;
                    string code = codeM.Groups[1].Value.Trim().ToUpperInvariant();
                    if (!Regex.IsMatch(code, @"^[A-Z]{2,6}-\d{3,4}$")) continue;

                    string actText = "";
                    var actM = RxAvWikiActress.Match(art);
                    if (actM.Success) actText = CleanText(actM.Groups[1].Value);

                    string title = "";
                    var altM = RxImgAlt.Match(art);
                    if (altM.Success) title = CleanText(altM.Groups[1].Value);

                    if (!ActressMatches(actText, actress) && !ActressMatches(title, actress)) continue;

                    if (byCode.ContainsKey(code))
                    {
                        byCode[code].Source = "DMM+AVWiki";
                        continue;
                    }

                    string cover = "";
                    var dsM = RxAvWikiDataSrc.Match(art);
                    if (dsM.Success) cover = dsM.Groups[1].Value;

                    string detail = avwUrl;
                    var rmM = RxAvWikiReadMore.Match(art);
                    if (rmM.Success) detail = rmM.Groups[1].Value;

                    byCode[code] = new VideoItem
                    {
                        ActressRank = actress.rank,
                        ActressName = actress.name,
                        ActressJpName = queryName,
                        Code = code,
                        Title = title,
                        StatusTag = "新作",
                        ReleaseDate = "最新收录",
                        Source = "AVWiki",
                        DetailUrl = detail,
                        CoverUrl = cover,
                        IsNew = !seenSet.Contains(code)
                    };
                    added++;
                }
            }

            return byCode.Values.Take(cfg.maxPerActress).ToList();
        }

        public static List<VideoItem> FetchAll(WatchlistData wl, PushConfig cfg, Action<int, int, string> onProgress, Action<string> log)
        {
            var seenSet = new HashSet<string>(wl.seenVideoCodes ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            var all = new List<VideoItem>();
            var lockObj = new object();
            int done = 0;
            int total = wl.top20.Count;

            // Parallel with bounded concurrency (8 threads) + parallel DMM/AV-Wiki inside each actress
            var sem = new SemaphoreSlim(8);
            var tasks = wl.top20.Select(actress => Task.Run(() =>
            {
                sem.Wait();
                try
                {
                    var items = FetchForActress(actress, seenSet, cfg, log);
                    lock (lockObj)
                    {
                        all.AddRange(items);
                        done++;
                        if (onProgress != null) onProgress(done, total, actress.name);
                    }
                }
                finally
                {
                    sem.Release();
                }
            })).ToArray();

            Task.WaitAll(tasks);

            // Deduplicate co-starring videos (keep highest-ranked actress, note co-star)
            var merged = new Dictionary<string, VideoItem>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in all.OrderBy(x => x.ActressRank))
            {
                if (merged.ContainsKey(item.Code))
                {
                    var existing = merged[item.Code];
                    if (existing.ActressName.IndexOf(item.ActressName, StringComparison.Ordinal) < 0)
                        existing.ActressName += " / " + item.ActressName;
                    if (existing.ReleaseDate == "-" && item.ReleaseDate != "-")
                        existing.ReleaseDate = item.ReleaseDate;
                }
                else
                {
                    item.JableMatchState = "pending";
                    merged[item.Code] = item;
                }
            }

            return merged.Values
                .OrderByDescending(x => x.IsNew)
                .ThenBy(x => x.ActressRank)
                .ThenByDescending(x => x.ReleaseDate)
                .ToList();
        }

        static readonly Regex RxCompilation = new Regex(@"(ベスト|\bBEST\b|総集編|オムニバス|詰め合わせ|コンプリート|\d{1,2}時間|\d+名|複数)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxRookieCue = new Regex(@"(新人|デビュー|DEBUT|初撮り|初登場|専属)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxSublinkAnchor = new Regex(@"<a\b[^>]*>([^<]+)</a>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static bool IsWithinRookieWindow(string relDate, bool includeUpcoming, bool isNewBadge, bool isReserve)
        {
            if (isReserve && !includeUpcoming) return false;
            DateTime dt;
            if (!string.IsNullOrWhiteSpace(relDate) &&
                DateTime.TryParseExact(relDate.Trim(), "yyyy/MM/dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
            {
                DateTime today = DateTime.Today;
                DateTime minDate = today.AddDays(-185); // 近半年（约6个月）
                DateTime maxDate = includeUpcoming ? today.AddDays(45) : today.AddDays(1);
                return dt >= minDate && dt <= maxDate;
            }
            return isNewBadge || (isReserve && includeUpcoming);
        }

        static string ExtractRookieActressName(string sublinkHtml, string sublinkText, string title)
        {
            if (!string.IsNullOrEmpty(sublinkHtml))
            {
                var am = RxSublinkAnchor.Match(sublinkHtml);
                if (am.Success)
                {
                    string candidate = CleanText(am.Groups[1].Value);
                    if (IsValidActressName(candidate)) return candidate;
                }
            }
            if (IsValidActressName(sublinkText)) return sublinkText;
            return "潜力新人";
        }

        static bool IsValidActressName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            string s = name.Trim();
            if (s.Length < 2 || s.Length > 20) return false;
            if (s.IndexOf("----", StringComparison.Ordinal) >= 0) return false;
            if (s == "-" || s == "—" || s.IndexOf("オムニバス", StringComparison.Ordinal) >= 0) return false;
            return true;
        }

        static readonly ActressInfo[] FeaturedRookies = new[]
        {
            new ActressInfo { rank = 1, name = "桐谷エマ", jpName = "桐谷エマ", modelUrl = "-" },
            new ActressInfo { rank = 2, name = "一宮留衣", jpName = "一宮るい", modelUrl = "-" }
        };

        public static List<VideoItem> FetchRookies(WatchlistData wl, PushConfig cfg, Action<int, int, string> onProgress, Action<string> log)
        {
            var seenSet = new HashSet<string>(wl != null && wl.seenVideoCodes != null ? wl.seenVideoCodes : new List<string>(), StringComparer.OrdinalIgnoreCase);
            var byCode = new Dictionary<string, VideoItem>(StringComparer.OrdinalIgnoreCase);
            var actressCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int maxRookies = 80;
            int rankCounter = 0;

            string encRookie = Uri.EscapeDataString("新人");
            var dmmSources = new[]
            {
                new { Name = "FANZA出道人气榜 P1", Url = "https://www.dmm.co.jp/mono/dvd/-/list/=/article=keyword/id=6002/sort=ranking/", RequireCue = false },
                new { Name = "FANZA出道人气榜 P2", Url = "https://www.dmm.co.jp/mono/dvd/-/list/=/article=keyword/id=6002/sort=ranking/page=2/", RequireCue = false },
                new { Name = "FANZA出道发售榜 P1", Url = "https://www.dmm.co.jp/mono/dvd/-/list/=/article=keyword/id=6002/sort=date/", RequireCue = false },
                new { Name = "FANZA出道发售榜 P2", Url = "https://www.dmm.co.jp/mono/dvd/-/list/=/article=keyword/id=6002/sort=date/page=2/", RequireCue = false },
                new { Name = "FANZA出道发售榜 P3", Url = "https://www.dmm.co.jp/mono/dvd/-/list/=/article=keyword/id=6002/sort=date/page=3/", RequireCue = false },
                new { Name = "DMM新人检索 P1", Url = "https://www.dmm.co.jp/mono/dvd/-/search/=/searchstr=" + encRookie + "/sort=date/", RequireCue = true },
                new { Name = "DMM新人检索 P2", Url = "https://www.dmm.co.jp/mono/dvd/-/search/=/searchstr=" + encRookie + "/sort=date/page=2/", RequireCue = true }
            };

            int totalSteps = FeaturedRookies.Length + dmmSources.Length + 1;
            int doneSteps = 0;

            // Step 1: Featured spotlight rookies (parallel fetch so key rising actresses like 桐谷エマ / 一宮留衣 are always tracked)
            var featuredCfg = new PushConfig
            {
                includeUpcoming = cfg == null || cfg.includeUpcoming,
                maxPerActress = 4
            };
            var featuredResults = new List<VideoItem>[FeaturedRookies.Length];
            var featuredTasks = Enumerable.Range(0, FeaturedRookies.Length).Select(idx => Task.Run(() =>
            {
                var a = FeaturedRookies[idx];
                try
                {
                    featuredResults[idx] = FetchForActress(a, seenSet, featuredCfg, log);
                }
                catch (Exception ex)
                {
                    if (log != null) log(string.Format("[实力新人/{0}] 检索失败: {1}", a.name, ex.Message));
                    featuredResults[idx] = new List<VideoItem>();
                }
                int d = Interlocked.Increment(ref doneSteps);
                if (onProgress != null) onProgress(d, totalSteps, a.name);
            })).ToArray();
            Task.WaitAll(featuredTasks);

            for (int i = 0; i < FeaturedRookies.Length; i++)
            {
                var items = featuredResults[i];
                if (items == null) continue;
                int kept = 0;
                foreach (var it in items)
                {
                    if (kept >= 3 || byCode.Count >= maxRookies) break;
                    if (byCode.ContainsKey(it.Code)) continue;
                    rankCounter++;
                    it.ActressRank = rankCounter;
                    it.StatusTag = it.StatusTag == "预约" ? "新人预约" : "实力新人";
                    it.Source = "重点新人";
                    it.JableMatchState = "pending";
                    byCode[it.Code] = it;
                    actressCounts[it.ActressName] = (actressCounts.ContainsKey(it.ActressName) ? actressCounts[it.ActressName] : 0) + 1;
                    if (!string.IsNullOrWhiteSpace(it.ActressJpName) && !string.Equals(it.ActressJpName, it.ActressName, StringComparison.OrdinalIgnoreCase))
                        actressCounts[it.ActressJpName] = (actressCounts.ContainsKey(it.ActressJpName) ? actressCounts[it.ActressJpName] : 0) + 1;
                    kept++;
                }
            }

            // Step 2: Concurrently fetch DMM debut rankings & 6-month release pages
            var htmlPages = new string[dmmSources.Length];
            var sem = new SemaphoreSlim(4);
            var pageTasks = Enumerable.Range(0, dmmSources.Length).Select(idx => Task.Run(() =>
            {
                sem.Wait();
                try
                {
                    htmlPages[idx] = HttpGet(dmmSources[idx].Url, "age_check_done=1", 9000);
                }
                catch (Exception ex)
                {
                    if (log != null) log(string.Format("[实力新人/{0}] 检索失败: {1}", dmmSources[idx].Name, ex.Message));
                    htmlPages[idx] = "";
                }
                finally
                {
                    sem.Release();
                    int d = Interlocked.Increment(ref doneSteps);
                    if (onProgress != null) onProgress(d, totalSteps, dmmSources[idx].Name);
                }
            })).ToArray();
            Task.WaitAll(pageTasks);

            for (int idx = 0; idx < dmmSources.Length; idx++)
            {
                var src = dmmSources[idx];
                string html = htmlPages[idx];
                if (string.IsNullOrEmpty(html)) continue;

                foreach (Match liM in RxLi.Matches(html))
                {
                    if (byCode.Count >= maxRookies) break;
                    string li = liM.Value;
                    var cidM = RxCid.Match(li);
                    if (!cidM.Success) continue;

                    string rawCid = cidM.Groups[1].Value;
                    string code = NormalizeCid(rawCid);
                    if (code == null) continue;

                    string subHtml = "";
                    string sublink = "";
                    var subM = RxSublink.Match(li);
                    if (subM.Success)
                    {
                        subHtml = subM.Groups[1].Value;
                        sublink = CleanText(subHtml);
                    }

                    string title = "";
                    var txtM = RxDmmTxt.Match(li);
                    if (txtM.Success) title = CleanText(txtM.Groups[1].Value);
                    if (string.IsNullOrEmpty(title))
                    {
                        var altM = RxImgAlt.Match(li);
                        if (altM.Success) title = CleanText(altM.Groups[1].Value);
                    }

                    if (RxCompilation.IsMatch(title ?? "")) continue;
                    if (src.RequireCue && !RxRookieCue.IsMatch(title ?? "")) continue;

                    bool isReserve = li.IndexOf("statusbox-st-reserve", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool isNewBadge = li.IndexOf("ico-st-new", StringComparison.OrdinalIgnoreCase) >= 0;

                    string relDate = "";
                    var rdM = RxReleaseDate.Match(li);
                    if (rdM.Success) relDate = rdM.Groups[1].Value;

                    if (!IsWithinRookieWindow(relDate, cfg == null || cfg.includeUpcoming, isNewBadge, isReserve))
                        continue;

                    string actressName = ExtractRookieActressName(subHtml, sublink, title);
                    if (actressName == "潜力新人" && !RxRookieCue.IsMatch(title ?? ""))
                        continue;

                    string cover = "";
                    var imgM = RxImgSrc.Match(li);
                    if (imgM.Success)
                    {
                        cover = imgM.Groups[1].Value;
                        if (cover.StartsWith("//")) cover = "https:" + cover;
                    }

                    bool isLimitedDup = rawCid.StartsWith("tk", StringComparison.OrdinalIgnoreCase)
                        || rawCid.StartsWith("k9", StringComparison.OrdinalIgnoreCase)
                        || rawCid.StartsWith("9", StringComparison.OrdinalIgnoreCase);

                    if (byCode.ContainsKey(code))
                    {
                        if (!isLimitedDup)
                        {
                            if (!string.IsNullOrEmpty(title)) byCode[code].Title = title;
                            if (!string.IsNullOrEmpty(relDate)) byCode[code].ReleaseDate = relDate;
                            if (!string.IsNullOrEmpty(cover)) byCode[code].CoverUrl = cover;
                            if (actressName != "潜力新人" && byCode[code].ActressName == "潜力新人") byCode[code].ActressName = actressName;
                            byCode[code].DetailUrl = "https://www.dmm.co.jp/mono/dvd/-/detail/=/cid=" + rawCid + "/";
                        }
                        continue;
                    }

                    int prevCnt;
                    if (actressName != "潜力新人" && actressCounts.TryGetValue(actressName, out prevCnt) && prevCnt >= 3)
                        continue;

                    rankCounter++;
                    if (actressName != "潜力新人")
                        actressCounts[actressName] = (actressCounts.ContainsKey(actressName) ? actressCounts[actressName] : 0) + 1;

                    byCode[code] = new VideoItem
                    {
                        ActressRank = rankCounter,
                        ActressName = actressName,
                        ActressJpName = actressName,
                        Code = code,
                        Title = title,
                        StatusTag = isReserve ? "新人预约" : "实力新人",
                        ReleaseDate = string.IsNullOrEmpty(relDate) ? (isNewBadge ? "最新出道" : "-") : relDate,
                        Source = "DMM新人",
                        DetailUrl = "https://www.dmm.co.jp/mono/dvd/-/detail/=/cid=" + rawCid + "/",
                        CoverUrl = cover,
                        JableMatchState = "pending",
                        IsNew = !seenSet.Contains(code)
                    };
                }
            }

            // Step 3: Fallback / supplement from AV-Wiki rookie search if fewer than 25 items
            if (byCode.Count < 25)
            {
                try
                {
                    string avwUrl = "https://av-wiki.net/?s=" + encRookie;
                    string avwHtml = HttpGet(avwUrl, "", 8000);
                    if (!string.IsNullOrEmpty(avwHtml))
                    {
                        foreach (Match artM in RxAvWikiArticle.Matches(avwHtml))
                        {
                            if (byCode.Count >= maxRookies) break;
                            string art = artM.Value;

                            var codeM = RxAvWikiCode.Match(art);
                            if (!codeM.Success) continue;
                            string code = codeM.Groups[1].Value.Trim().ToUpperInvariant();
                            if (!Regex.IsMatch(code, @"^[A-Z]{2,6}-\d{3,4}$")) continue;

                            string actText = "";
                            var actM = RxAvWikiActress.Match(art);
                            if (actM.Success) actText = CleanText(actM.Groups[1].Value);

                            string title = "";
                            var altM = RxImgAlt.Match(art);
                            if (altM.Success) title = CleanText(altM.Groups[1].Value);

                            if (RxCompilation.IsMatch(title ?? "")) continue;
                            if (!RxRookieCue.IsMatch(title ?? "")) continue;

                            if (byCode.ContainsKey(code))
                            {
                                byCode[code].Source = "DMM+AVWiki新人";
                                continue;
                            }

                            string actressName = IsValidActressName(actText) ? actText : "潜力新人";
                            int prevCnt;
                            if (actressName != "潜力新人" && actressCounts.TryGetValue(actressName, out prevCnt) && prevCnt >= 3)
                                continue;

                            string cover = "";
                            var dsM = RxAvWikiDataSrc.Match(art);
                            if (dsM.Success) cover = dsM.Groups[1].Value;

                            string detail = avwUrl;
                            var rmM = RxAvWikiReadMore.Match(art);
                            if (rmM.Success) detail = rmM.Groups[1].Value;

                            rankCounter++;
                            if (actressName != "潜力新人")
                                actressCounts[actressName] = (actressCounts.ContainsKey(actressName) ? actressCounts[actressName] : 0) + 1;

                            byCode[code] = new VideoItem
                            {
                                ActressRank = rankCounter,
                                ActressName = actressName,
                                ActressJpName = actressName,
                                Code = code,
                                Title = title,
                                StatusTag = "实力新人",
                                ReleaseDate = "近期出道",
                                Source = "AVWiki新人",
                                DetailUrl = detail,
                                CoverUrl = cover,
                                JableMatchState = "pending",
                                IsNew = !seenSet.Contains(code)
                            };
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (log != null) log("[实力新人/AV-Wiki] 检索失败: " + ex.Message);
                }
            }
            Interlocked.Increment(ref doneSteps);
            if (onProgress != null) onProgress(totalSteps, totalSteps, "实力新人汇总");

            return byCode.Values
                .OrderByDescending(x => x.IsNew)
                .ThenBy(x => x.ActressRank)
                .ThenByDescending(x => x.ReleaseDate)
                .ToList();
        }
    }

    static class VideoCacheStore
    {
        static readonly object CacheLock = new object();
        static Dictionary<string, VideoCacheEntry> _cache;

        static Dictionary<string, VideoCacheEntry> EnsureLoaded()
        {
            if (_cache != null) return _cache;
            var dict = new Dictionary<string, VideoCacheEntry>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(Program.CachePath))
                {
                    var js = new JavaScriptSerializer { MaxJsonLength = 20 * 1024 * 1024 };
                    var raw = js.Deserialize<Dictionary<string, VideoCacheEntry>>(File.ReadAllText(Program.CachePath, Encoding.UTF8));
                    if (raw != null)
                    {
                        foreach (var kv in raw)
                        {
                            if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value != null)
                                dict[kv.Key.Trim().ToUpperInvariant()] = kv.Value;
                        }
                    }
                }
            }
            catch { }
            _cache = dict;
            return _cache;
        }

        public static VideoCacheEntry Get(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            lock (CacheLock)
            {
                var map = EnsureLoaded();
                VideoCacheEntry e;
                if (map.TryGetValue(code.Trim().ToUpperInvariant(), out e)) return e;
                return null;
            }
        }

        public static void Set(string code, VideoCacheEntry entry)
        {
            if (string.IsNullOrWhiteSpace(code) || entry == null) return;
            string key = code.Trim().ToUpperInvariant();
            entry.code = key;
            lock (CacheLock)
            {
                var map = EnsureLoaded();
                map[key] = entry;
            }
        }

        public static void Remove(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return;
            lock (CacheLock)
            {
                var map = EnsureLoaded();
                map.Remove(code.Trim().ToUpperInvariant());
            }
        }

        public static void ClearNotFound()
        {
            lock (CacheLock)
            {
                var map = EnsureLoaded();
                var keys = map.Where(kv => kv.Value != null && kv.Value.state != "matched").Select(kv => kv.Key).ToList();
                foreach (var k in keys) map.Remove(k);
            }
            Save();
        }

        public static bool IsFreshNotFound(VideoCacheEntry e)
        {
            if (e == null || e.state != "not_found" || string.IsNullOrWhiteSpace(e.checkedAtUtc)) return false;
            DateTime dt;
            if (!DateTime.TryParse(
                e.checkedAtUtc,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                out dt))
                return false;
            return (DateTime.UtcNow - dt).TotalHours < 2.0;
        }

        public static void Save()
        {
            lock (CacheLock)
            {
                try
                {
                    var map = EnsureLoaded();
                    var ordered = new Dictionary<string, VideoCacheEntry>();
                    foreach (var k in map.Keys.OrderBy(x => x, StringComparer.Ordinal))
                        ordered[k] = map[k];
                    var js = new JavaScriptSerializer { MaxJsonLength = 20 * 1024 * 1024 };
                    File.WriteAllText(Program.CachePath, Program.FormatJson(js.Serialize(ordered)), new UTF8Encoding(false));
                }
                catch { }
            }
        }
    }

    public class JableVerifyStats
    {
        public int MatchedCount { get; set; }
        public int NotFoundCount { get; set; }
        public int ErrorCount { get; set; }
        public int CachedCount { get; set; }
        public string ActiveEngine { get; set; }
        public bool ProbeFailedAll { get; set; }
        public bool BingRedirectedToCn { get; set; }
        public string DiagnosticSummary { get; set; }
    }

    static class JableMatcher
    {
        enum SearchEngineKind { SerperApi, BraveApi, BingRss, BingHtml, DuckDuckGoLite }

        class SearchHit
        {
            public string Url;
            public string Slug;
            public string Title;
            public string Snippet;
        }

        class EngineProbeResult
        {
            public SearchEngineKind Kind;
            public bool ReturnedJableHits;
            public bool RedirectedToCn;
            public int StatusCode;
            public string FinalHost;
            public int RawCount;
            public int HitCount;
            public long ElapsedMs;
            public string Error;
        }

        static string EngineDisplayName(SearchEngineKind k)
        {
            if (k == SearchEngineKind.SerperApi) return "Serper Google API";
            if (k == SearchEngineKind.BraveApi) return "Brave Search API";
            if (k == SearchEngineKind.BingRss) return "Bing RSS";
            if (k == SearchEngineKind.BingHtml) return "Bing 网页";
            return "DuckDuckGo Lite";
        }

        static readonly Regex RxAnchorTag = new Regex(@"<a\b([^>]*)>([\s\S]*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxHrefAttr = new Regex(@"\bhref\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxDdgLiteSnippet = new Regex(@"<td\b[^>]*class\s*=\s*[""'][^""']*result-snippet[^""']*[""'][^>]*>([\s\S]*?)</td>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly Regex RxRssItem = new Regex(@"<item\b[^>]*>([\s\S]*?)</item>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxRssTitle = new Regex(@"<title>([\s\S]*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxRssLink = new Regex(@"<link>([\s\S]*?)</link>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxRssDesc = new Regex(@"<description>([\s\S]*?)</description>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxBingAlgo = new Regex(@"<li\b[^>]*class=""[^""]*b_algo[^""]*""[^>]*>([\s\S]*?)</li>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxBingH2 = new Regex(@"<h2\b[^>]*>[\s\S]*?<a[^>]+href=""([^""]+)""[^>]*>([\s\S]*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxBingCite = new Regex(@"<cite\b[^>]*>([\s\S]*?)</cite>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxBingP = new Regex(@"<p\b[^>]*>([\s\S]*?)</p>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxDdgBlock = new Regex(@"<div\b[^>]*class=""[^""]*result__body[^""]*""[^>]*>([\s\S]*?)</div>\s*</div>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxDdgLink = new Regex(@"<a\b[^>]*class=""[^""]*result__a[^""]*""[^>]+href=""([^""]+)""[^>]*>([\s\S]*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxDdgSnippet = new Regex(@"class=""[^""]*result__snippet[^""]*""[^>]*>([\s\S]*?)</(?:a|div|span)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxJableVideoUrl = new Regex(@"https?://(?:www\.)?jable\.tv/videos/([a-z0-9][a-z0-9-]{2,48})(?:/|\b|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxJableBarePath = new Regex(@"jable\.tv\s*(?:/|›|&rsaquo;|>)\s*videos\s*(?:/|›|&rsaquo;|>)\s*([a-z0-9][a-z0-9-]{2,48})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxBingUParam = new Regex(@"[?&]u=(a1[A-Za-z0-9\-_]+)", RegexOptions.Compiled);
        static readonly Regex RxDdgUddg = new Regex(@"[?&]uddg=([^&""']+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static string DecodeRedirectUrl(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string s = WebUtility.HtmlDecode(raw).Trim();

            var mU = RxBingUParam.Match(s);
            if (mU.Success)
            {
                try
                {
                    string b64 = mU.Groups[1].Value.Substring(2).Replace('-', '+').Replace('_', '/');
                    int mod = b64.Length % 4;
                    if (mod > 0) b64 += new string('=', 4 - mod);
                    string dec = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                    if (Program.IsSafeHttpUrl(dec)) return dec;
                }
                catch { }
            }

            var mDdg = RxDdgUddg.Match(s);
            if (mDdg.Success)
            {
                try
                {
                    string dec = Uri.UnescapeDataString(mDdg.Groups[1].Value);
                    if (Program.IsSafeHttpUrl(dec)) return dec;
                }
                catch { }
            }

            return s;
        }

        static string ExtractJableSlug(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string decoded = DecodeRedirectUrl(text);
            var m = RxJableVideoUrl.Match(decoded);
            if (m.Success) return m.Groups[1].Value.Trim().TrimEnd('-').ToLowerInvariant();
            var m2 = RxJableBarePath.Match(decoded);
            if (m2.Success) return m2.Groups[1].Value.Trim().TrimEnd('-').ToLowerInvariant();
            return null;
        }

        static string CleanJableTitle(string rawTitle, string code)
        {
            string t = Fetcher.CleanText(rawTitle);
            if (string.IsNullOrEmpty(t)) return "";
            t = Regex.Replace(t, @"\s*[-|–—]\s*Jable\.TV.*$", "", RegexOptions.IgnoreCase).Trim();
            t = Regex.Replace(t, @"\s*Jable\.TV.*$", "", RegexOptions.IgnoreCase).Trim();
            if (!string.IsNullOrEmpty(code))
            {
                t = Regex.Replace(t, @"^\s*" + Regex.Escape(code) + @"(?:-[a-z0-9]+)?[\s:：\-–—]*", "", RegexOptions.IgnoreCase).Trim();
            }
            return t;
        }

        static string CleanJableSnippet(string rawSnippet)
        {
            string s = Fetcher.CleanText(rawSnippet);
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, @"https?://\S+", "").Trim();
            s = Regex.Replace(s, @"Jable\.TV\s*(免費高清AV在線看|免费高清AV在线看|AV在線看)?", "", RegexOptions.IgnoreCase).Trim();
            return s;
        }

        static List<SearchHit> ParseBingRss(string xml, out int rawItemCount)
        {
            var hits = new List<SearchHit>();
            rawItemCount = 0;
            if (string.IsNullOrEmpty(xml)) return hits;

            foreach (Match m in RxRssItem.Matches(xml))
            {
                rawItemCount++;
                string block = m.Groups[1].Value;
                string link = RxRssLink.Match(block).Success ? RxRssLink.Match(block).Groups[1].Value : "";
                string title = RxRssTitle.Match(block).Success ? RxRssTitle.Match(block).Groups[1].Value : "";
                string desc = RxRssDesc.Match(block).Success ? RxRssDesc.Match(block).Groups[1].Value : "";

                string slug = ExtractJableSlug(link) ?? ExtractJableSlug(desc) ?? ExtractJableSlug(title);
                if (!string.IsNullOrEmpty(slug))
                {
                    hits.Add(new SearchHit
                    {
                        Slug = slug,
                        Url = "https://jable.tv/videos/" + slug + "/",
                        Title = Fetcher.CleanText(title),
                        Snippet = CleanJableSnippet(desc)
                    });
                }
            }
            return hits;
        }

        static List<SearchHit> ParseBingHtml(string html, out int rawItemCount)
        {
            var hits = new List<SearchHit>();
            rawItemCount = 0;
            if (string.IsNullOrEmpty(html)) return hits;

            foreach (Match m in RxBingAlgo.Matches(html))
            {
                rawItemCount++;
                string block = m.Groups[1].Value;
                string href = "";
                string title = "";
                var h2m = RxBingH2.Match(block);
                if (h2m.Success)
                {
                    href = h2m.Groups[1].Value;
                    title = Fetcher.CleanText(h2m.Groups[2].Value);
                }
                string cite = RxBingCite.Match(block).Success ? Fetcher.CleanText(RxBingCite.Match(block).Groups[1].Value) : "";
                string desc = RxBingP.Match(block).Success ? CleanJableSnippet(RxBingP.Match(block).Groups[1].Value) : "";

                string slug = ExtractJableSlug(href) ?? ExtractJableSlug(cite) ?? ExtractJableSlug(block);
                if (!string.IsNullOrEmpty(slug))
                {
                    hits.Add(new SearchHit
                    {
                        Slug = slug,
                        Url = "https://jable.tv/videos/" + slug + "/",
                        Title = title,
                        Snippet = desc
                    });
                }
            }
            return hits;
        }

        static List<SearchHit> ParseDuckDuckGoHtml(string html, out int rawItemCount)
        {
            var hits = new List<SearchHit>();
            rawItemCount = 0;
            if (string.IsNullOrEmpty(html)) return hits;

            var blocks = RxDdgBlock.Matches(html);
            if (blocks.Count > 0)
            {
                foreach (Match bm in blocks)
                {
                    string b = bm.Groups[1].Value;
                    var lm = RxDdgLink.Match(b);
                    if (!lm.Success) continue;
                    rawItemCount++;
                    string slug = ExtractJableSlug(lm.Groups[1].Value) ?? ExtractJableSlug(b);
                    if (!string.IsNullOrEmpty(slug))
                    {
                        var sm = RxDdgSnippet.Match(b);
                        hits.Add(new SearchHit
                        {
                            Slug = slug,
                            Url = "https://jable.tv/videos/" + slug + "/",
                            Title = Fetcher.CleanText(lm.Groups[2].Value),
                            Snippet = sm.Success ? CleanJableSnippet(sm.Groups[1].Value) : ""
                        });
                    }
                }
            }
            else
            {
                foreach (Match lm in RxDdgLink.Matches(html))
                {
                    rawItemCount++;
                    string slug = ExtractJableSlug(lm.Groups[1].Value);
                    if (!string.IsNullOrEmpty(slug))
                    {
                        hits.Add(new SearchHit
                        {
                            Slug = slug,
                            Url = "https://jable.tv/videos/" + slug + "/",
                            Title = Fetcher.CleanText(lm.Groups[2].Value),
                            Snippet = ""
                        });
                    }
                }
            }
            return hits;
        }

        static List<SearchHit> ParseDuckDuckGoLite(string html, out int rawItemCount)
        {
            var hits = new List<SearchHit>();
            rawItemCount = 0;
            if (string.IsNullOrEmpty(html)) return hits;

            var snips = RxDdgLiteSnippet.Matches(html);
            int snipIdx = 0;
            foreach (Match am in RxAnchorTag.Matches(html))
            {
                string attrs = am.Groups[1].Value;
                if (attrs.IndexOf("result-link", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var hm = RxHrefAttr.Match(attrs);
                if (!hm.Success) continue;

                rawItemCount++;
                string href = hm.Groups[1].Value;
                string title = Fetcher.CleanText(am.Groups[2].Value);
                string snip = snipIdx < snips.Count ? CleanJableSnippet(snips[snipIdx].Groups[1].Value) : "";
                snipIdx++;
                string slug = ExtractJableSlug(href) ?? ExtractJableSlug(title) ?? ExtractJableSlug(snip);
                if (!string.IsNullOrEmpty(slug))
                {
                    hits.Add(new SearchHit
                    {
                        Slug = slug,
                        Url = "https://jable.tv/videos/" + slug + "/",
                        Title = title,
                        Snippet = snip
                    });
                }
            }
            if (hits.Count == 0)
            {
                int fbRaw;
                var ddgFallback = ParseDuckDuckGoHtml(html, out fbRaw);
                if (fbRaw > rawItemCount) rawItemCount = fbRaw;
                hits.AddRange(ddgFallback);
            }
            return hits;
        }

        static List<SearchHit> QuerySerperApi(string apiKey, string query, int timeoutMs, out bool ok, out int rawCnt, out int statusCode, out string errMsg)
        {
            ok = false;
            rawCnt = 0;
            statusCode = 0;
            errMsg = "";
            var hits = new List<SearchHit>();
            try
            {
                var js = new JavaScriptSerializer();
                string payload = js.Serialize(new { q = query, num = 10, gl = "us", hl = "zh-tw" });
                var req = (HttpWebRequest)WebRequest.Create("https://google.serper.dev/search");
                req.Method = "POST";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.KeepAlive = true;
                req.ContentType = "application/json; charset=utf-8";
                req.Headers.Add("X-API-KEY", apiKey.Trim());
                byte[] bytes = Encoding.UTF8.GetBytes(payload);
                req.ContentLength = bytes.Length;
                using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    statusCode = (int)resp.StatusCode;
                    string json = sr.ReadToEnd();
                    var root = js.DeserializeObject(json) as Dictionary<string, object>;
                    if (root != null)
                    {
                        ok = true;
                        var org = root.ContainsKey("organic") ? root["organic"] as object[] : null;
                        if (org != null)
                        {
                            foreach (var itemObj in org)
                            {
                                var obj = itemObj as Dictionary<string, object>;
                                if (obj == null) continue;
                                rawCnt++;
                                string link = obj.ContainsKey("link") ? Convert.ToString(obj["link"]) : "";
                                string title = obj.ContainsKey("title") ? Convert.ToString(obj["title"]) : "";
                                string snip = obj.ContainsKey("snippet") ? Convert.ToString(obj["snippet"]) : "";
                                string slug = ExtractJableSlug(link) ?? ExtractJableSlug(snip);
                                if (!string.IsNullOrEmpty(slug))
                                {
                                    hits.Add(new SearchHit
                                    {
                                        Slug = slug,
                                        Url = "https://jable.tv/videos/" + slug + "/",
                                        Title = Fetcher.CleanText(title),
                                        Snippet = CleanJableSnippet(snip)
                                    });
                                }
                            }
                        }
                    }
                }
            }
            catch (WebException wex)
            {
                var r = wex.Response as HttpWebResponse;
                if (r != null) statusCode = (int)r.StatusCode;
                errMsg = wex.Message;
            }
            catch (Exception ex)
            {
                errMsg = ex.Message;
            }
            return hits;
        }

        static List<SearchHit> QueryBraveApi(string apiKey, string query, int timeoutMs, out bool ok, out int rawCnt, out int statusCode, out string errMsg)
        {
            ok = false;
            rawCnt = 0;
            statusCode = 0;
            errMsg = "";
            var hits = new List<SearchHit>();
            try
            {
                string url = "https://api.search.brave.com/res/v1/web/search?q=" + Uri.EscapeDataString(query) + "&safesearch=off&count=10";
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.KeepAlive = true;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.Accept = "application/json";
                req.Headers.Add("X-Subscription-Token", apiKey.Trim());
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    statusCode = (int)resp.StatusCode;
                    string json = sr.ReadToEnd();
                    var js = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                    var root = js.DeserializeObject(json) as Dictionary<string, object>;
                    if (root != null)
                    {
                        ok = true;
                        var web = root.ContainsKey("web") ? root["web"] as Dictionary<string, object> : null;
                        var results = web != null && web.ContainsKey("results") ? web["results"] as object[] : null;
                        if (results != null)
                        {
                            foreach (var itemObj in results)
                            {
                                var obj = itemObj as Dictionary<string, object>;
                                if (obj == null) continue;
                                rawCnt++;
                                string link = obj.ContainsKey("url") ? Convert.ToString(obj["url"]) : "";
                                string title = obj.ContainsKey("title") ? Convert.ToString(obj["title"]) : "";
                                string snip = obj.ContainsKey("description") ? Convert.ToString(obj["description"]) : "";
                                string slug = ExtractJableSlug(link) ?? ExtractJableSlug(snip);
                                if (!string.IsNullOrEmpty(slug))
                                {
                                    hits.Add(new SearchHit
                                    {
                                        Slug = slug,
                                        Url = "https://jable.tv/videos/" + slug + "/",
                                        Title = Fetcher.CleanText(title),
                                        Snippet = CleanJableSnippet(snip)
                                    });
                                }
                            }
                        }
                    }
                }
            }
            catch (WebException wex)
            {
                var r = wex.Response as HttpWebResponse;
                if (r != null) statusCode = (int)r.StatusCode;
                errMsg = wex.Message;
            }
            catch (Exception ex)
            {
                errMsg = ex.Message;
            }
            return hits;
        }

        static List<SearchHit> QuerySingleEngine(SearchEngineKind engine, PushConfig cfg, string query, int timeoutMs, out bool engineOk, out int rawCnt, out int statusCode, out string finalHost, out string errMsg, Action<string> log)
        {
            engineOk = false;
            rawCnt = 0;
            statusCode = 0;
            finalHost = "";
            errMsg = "";
            string encQ = Uri.EscapeDataString(query);

            if (engine == SearchEngineKind.SerperApi)
            {
                finalHost = "google.serper.dev";
                var res = QuerySerperApi(cfg != null ? (cfg.searchApiKey ?? "") : "", query, timeoutMs, out engineOk, out rawCnt, out statusCode, out errMsg);
                if (!engineOk && !string.IsNullOrEmpty(errMsg) && log != null) log("Serper API 错误 (HTTP " + statusCode + "): " + errMsg);
                return res;
            }
            if (engine == SearchEngineKind.BraveApi)
            {
                finalHost = "api.search.brave.com";
                var res = QueryBraveApi(cfg != null ? (cfg.searchApiKey ?? "") : "", query, timeoutMs, out engineOk, out rawCnt, out statusCode, out errMsg);
                if (!engineOk && !string.IsNullOrEmpty(errMsg) && log != null) log("Brave API 错误 (HTTP " + statusCode + "): " + errMsg);
                return res;
            }

            try
            {
                if (engine == SearchEngineKind.BingRss)
                {
                    string xml = Fetcher.HttpGetWithMeta("https://www.bing.com/search?format=rss&adlt=off&ensearch=1&cc=US&setlang=en&q=" + encQ, "SRCHHPGUSR=ADLT=OFF", timeoutMs, out finalHost, out statusCode);
                    if (!string.IsNullOrEmpty(xml) && xml.IndexOf("<channel", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        engineOk = true;
                        return ParseBingRss(xml, out rawCnt);
                    }
                    errMsg = "非 RSS 响应";
                }
                else if (engine == SearchEngineKind.BingHtml)
                {
                    string html = Fetcher.HttpGetWithMeta("https://www.bing.com/search?adlt=off&ensearch=1&cc=US&setlang=en&q=" + encQ, "SRCHHPGUSR=ADLT=OFF", timeoutMs, out finalHost, out statusCode);
                    if (!string.IsNullOrEmpty(html) && html.IndexOf("bing", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        engineOk = true;
                        return ParseBingHtml(html, out rawCnt);
                    }
                    errMsg = "非 Bing 页面";
                }
                else
                {
                    string html = Fetcher.HttpPostForm("https://lite.duckduckgo.com/lite/", "q=" + encQ + "&kp=-2", "", timeoutMs, out finalHost, out statusCode);
                    if (statusCode == 202)
                    {
                        errMsg = "HTTP 202（限流/挑战页）";
                        return new List<SearchHit>();
                    }
                    if (!string.IsNullOrEmpty(html) && html.IndexOf("duckduckgo", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        engineOk = true;
                        return ParseDuckDuckGoLite(html, out rawCnt);
                    }
                    errMsg = "空响应";
                }
            }
            catch (WebException wex)
            {
                var r = wex.Response as HttpWebResponse;
                if (r != null)
                {
                    statusCode = (int)r.StatusCode;
                    finalHost = r.ResponseUri != null ? r.ResponseUri.Host : "";
                }
                errMsg = wex.Message;
                if (log != null) log(EngineDisplayName(engine) + " 索引查询失败: " + wex.Message);
            }
            catch (Exception ex)
            {
                errMsg = ex.Message;
                if (log != null) log(EngineDisplayName(engine) + " 索引查询失败: " + ex.Message);
            }

            return new List<SearchHit>();
        }

        static string BuildProbeQuery(WatchlistData wl)
        {
            var sampleCodes = new List<string>();
            if (wl != null && wl.seenVideoCodes != null)
            {
                foreach (var c in wl.seenVideoCodes.Reverse<string>())
                {
                    if (!string.IsNullOrWhiteSpace(c) && Regex.IsMatch(c, @"^[A-Z]{2,6}-\d{3,4}$"))
                    {
                        sampleCodes.Add("\"" + c + "\"");
                        if (sampleCodes.Count >= 3) break;
                    }
                }
            }
            if (sampleCodes.Count == 0)
                return "site:jable.tv (\"SNOS-525\" OR \"IPZZ-983\" OR \"SODS-099\")";
            return "site:jable.tv (" + string.Join(" OR ", sampleCodes) + ")";
        }

        // Fast 1-shot parallel probe: detects which public search engine returns jable.tv/videos/ on current network/proxy
        static List<SearchEngineKind> ProbeHealthyEngines(PushConfig cfg, WatchlistData wl, out bool bingToCn, out string diagnosticText, Action<string> log)
        {
            bingToCn = false;
            var candidateKinds = new List<SearchEngineKind>();

            bool hasApiKey = cfg != null && !string.IsNullOrWhiteSpace(cfg.searchApiKey);
            if (hasApiKey && string.Equals(cfg.searchApiProvider, "serper", StringComparison.OrdinalIgnoreCase))
                candidateKinds.Add(SearchEngineKind.SerperApi);
            else if (hasApiKey && string.Equals(cfg.searchApiProvider, "brave", StringComparison.OrdinalIgnoreCase))
                candidateKinds.Add(SearchEngineKind.BraveApi);

            // Always include free public engines as fallback or default
            candidateKinds.Add(SearchEngineKind.BingRss);
            candidateKinds.Add(SearchEngineKind.BingHtml);
            candidateKinds.Add(SearchEngineKind.DuckDuckGoLite);

            string probeQ = BuildProbeQuery(wl);
            var results = new EngineProbeResult[candidateKinds.Count];
            var tasks = new Task[candidateKinds.Count];

            for (int i = 0; i < candidateKinds.Count; i++)
            {
                int idx = i;
                var kind = candidateKinds[i];
                tasks[i] = Task.Run(() =>
                {
                    var sw = Stopwatch.StartNew();
                    bool ok;
                    int rawCnt, sc;
                    string host, err;
                    var hits = QuerySingleEngine(kind, cfg, probeQ, 6000, out ok, out rawCnt, out sc, out host, out err, log);
                    sw.Stop();
                    bool isCn = !string.IsNullOrEmpty(host) && host.StartsWith("cn.", StringComparison.OrdinalIgnoreCase);
                    results[idx] = new EngineProbeResult
                    {
                        Kind = kind,
                        ReturnedJableHits = ok && hits.Count > 0,
                        RedirectedToCn = isCn,
                        StatusCode = sc,
                        FinalHost = host,
                        RawCount = rawCnt,
                        HitCount = hits.Count,
                        ElapsedMs = sw.ElapsedMilliseconds,
                        Error = err
                    };
                });
            }
            Task.WaitAll(tasks);

            var sbDiag = new StringBuilder();
            sbDiag.AppendLine("探测时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sbDiag.AppendLine("探测语句：" + probeQ);
            foreach (var r in results)
            {
                if (r == null) continue;
                if (r.RedirectedToCn) bingToCn = true;
                string statusText = r.ReturnedJableHits
                    ? string.Format("✓ 可用（命中 {0}/{1} 条，{2}ms，主机 {3}）", r.HitCount, r.RawCount, r.ElapsedMs, r.FinalHost)
                    : string.Format("✗ 无有效命中（HTTP {0}，主机 {1}，原始 {2} 条，{3}ms{4}）",
                        r.StatusCode,
                        string.IsNullOrEmpty(r.FinalHost) ? "-" : r.FinalHost,
                        r.RawCount,
                        r.ElapsedMs,
                        string.IsNullOrEmpty(r.Error) ? (r.RedirectedToCn ? "，被代理直连至国内版 cn.bing.com 已屏蔽" : "，可能被安全搜索过滤") : ("，" + r.Error));
                sbDiag.AppendLine(string.Format("- {0}: {1}", EngineDisplayName(r.Kind), statusText));
            }
            diagnosticText = sbDiag.ToString().Trim();
            try { File.WriteAllText(Program.ProbeLogPath, diagnosticText, new UTF8Encoding(false)); } catch { }

            // Prioritize configured official API if healthy; otherwise fastest healthy free engine
            var healthy = results
                .Where(r => r != null && r.ReturnedJableHits)
                .OrderBy(r => (r.Kind == SearchEngineKind.SerperApi || r.Kind == SearchEngineKind.BraveApi) ? 0 : 1)
                .ThenBy(r => r.ElapsedMs)
                .Select(r => r.Kind)
                .ToList();
            return healthy;
        }

        static List<SearchHit> QueryWithHealthyEngines(List<SearchEngineKind> engines, PushConfig cfg, string query, out bool anyEngineSucceeded, out int maxRawCount, Action<string> log)
        {
            anyEngineSucceeded = false;
            maxRawCount = 0;
            if (engines == null || engines.Count == 0) return new List<SearchHit>();

            foreach (var eng in engines)
            {
                bool ok;
                int rawCnt, sc;
                string host, err;
                var hits = QuerySingleEngine(eng, cfg, query, 6000, out ok, out rawCnt, out sc, out host, out err, log);
                if (ok)
                {
                    anyEngineSucceeded = true;
                    maxRawCount = rawCnt;
                    return hits;
                }
            }
            return new List<SearchHit>();
        }

        public static void ApplyCachedDataToAll(List<VideoItem> items)
        {
            if (items == null) return;
            foreach (var it in items)
            {
                var cached = VideoCacheStore.Get(it.Code);
                if (cached != null)
                {
                    if (cached.state == "matched" && Program.IsSafeHttpUrl(cached.jableUrl))
                        ApplyCacheToItem(it, cached);
                    else if (VideoCacheStore.IsFreshNotFound(cached))
                        ApplyCacheToItem(it, cached);
                    else
                    {
                        // Preserve any previously translated text while keeping verification pending
                        if (!string.IsNullOrWhiteSpace(cached.titleZh)) it.TitleZh = cached.titleZh;
                        if (!string.IsNullOrWhiteSpace(cached.introZh)) it.IntroZh = cached.introZh;
                        if (!string.IsNullOrWhiteSpace(cached.introJp)) it.IntroJp = cached.introJp;
                        if (!string.IsNullOrWhiteSpace(cached.studio)) it.Studio = cached.studio;
                        if (!string.IsNullOrWhiteSpace(cached.duration)) it.Duration = cached.duration;
                    }
                }
            }
        }

        static SearchHit FindBestMatchForCode(List<SearchHit> hits, string code)
        {
            if (hits == null || hits.Count == 0 || string.IsNullOrWhiteSpace(code)) return null;
            string codeLower = code.Trim().ToLowerInvariant();
            SearchHit best = null;
            int bestScore = -1;

            foreach (var h in hits)
            {
                if (h == null || string.IsNullOrEmpty(h.Slug)) continue;
                string slug = h.Slug.ToLowerInvariant();
                int score = -1;
                if (slug == codeLower + "-c")
                    score = 30; // Prefer Chinese-subbed edition when available
                else if (slug == codeLower)
                    score = 20; // Exact standard code URL
                else if (slug.StartsWith(codeLower + "-", StringComparison.Ordinal))
                    score = (slug.EndsWith("-c", StringComparison.Ordinal) || slug.Contains("-ch")) ? 25 : 10;

                if (score > 0 && !string.IsNullOrEmpty(h.Title)) score += 2;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = h;
                }
            }
            return best;
        }

        static void ApplyCacheToItem(VideoItem item, VideoCacheEntry entry)
        {
            if (item == null || entry == null) return;
            item.JableMatchState = entry.state ?? "pending";
            item.JableMatched = (entry.state == "matched" && Program.IsSafeHttpUrl(entry.jableUrl));
            if (item.JableMatched)
            {
                item.MatchedJableUrl = entry.jableUrl;
                item.HasChineseSub = entry.hasChineseSub;
                if (!string.IsNullOrWhiteSpace(entry.jableTitle)) item.JableTitle = entry.jableTitle;
                if (!string.IsNullOrWhiteSpace(entry.jableSnippet)) item.JableSnippet = entry.jableSnippet;
            }
            if (!string.IsNullOrWhiteSpace(entry.introJp)) item.IntroJp = entry.introJp;
            if (!string.IsNullOrWhiteSpace(entry.studio)) item.Studio = entry.studio;
            if (!string.IsNullOrWhiteSpace(entry.duration)) item.Duration = entry.duration;
            if (!string.IsNullOrWhiteSpace(entry.titleZh)) item.TitleZh = entry.titleZh;
            if (!string.IsNullOrWhiteSpace(entry.introZh)) item.IntroZh = entry.introZh;
        }

        static void ApplyMatchHit(VideoItem item, SearchHit best)
        {
            string cleanTitle = CleanJableTitle(best.Title, item.Code);
            bool hasCnSub = best.Slug.EndsWith("-c", StringComparison.OrdinalIgnoreCase)
                || best.Slug.IndexOf("-ch", StringComparison.OrdinalIgnoreCase) >= 0
                || (best.Title ?? "").IndexOf("中文字幕", StringComparison.OrdinalIgnoreCase) >= 0
                || (best.Title ?? "").IndexOf("中字", StringComparison.OrdinalIgnoreCase) >= 0;

            item.JableMatched = true;
            item.JableMatchState = "matched";
            item.MatchedJableUrl = best.Url;
            item.HasChineseSub = hasCnSub;
            if (!string.IsNullOrWhiteSpace(cleanTitle)) item.JableTitle = cleanTitle;
            if (!string.IsNullOrWhiteSpace(best.Snippet)) item.JableSnippet = best.Snippet;

            var existing = VideoCacheStore.Get(item.Code) ?? new VideoCacheEntry { code = item.Code };
            existing.state = "matched";
            existing.jableUrl = best.Url;
            existing.hasChineseSub = hasCnSub;
            if (!string.IsNullOrWhiteSpace(cleanTitle)) existing.jableTitle = cleanTitle;
            if (!string.IsNullOrWhiteSpace(best.Snippet)) existing.jableSnippet = best.Snippet;
            existing.checkedAtUtc = DateTime.UtcNow.ToString("o");
            VideoCacheStore.Set(item.Code, existing);
        }

        public static void VerifySingle(VideoItem item, PushConfig cfg, WatchlistData wl, Action<string> log)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Code)) return;
            VideoCacheStore.Remove(item.Code);
            bool bingCn;
            string diag;
            var engines = ProbeHealthyEngines(cfg, wl, out bingCn, out diag, log);
            bool ok = false;
            int rawCnt = 0;
            var hits = engines.Count > 0
                ? QueryWithHealthyEngines(engines, cfg, "site:jable.tv \"" + item.Code + "\"", out ok, out rawCnt, log)
                : new List<SearchHit>();
            var best = FindBestMatchForCode(hits, item.Code);
            if (best != null)
            {
                ApplyMatchHit(item, best);
            }
            else if (ok)
            {
                item.JableMatched = false;
                item.JableMatchState = "not_found";
                item.MatchedJableUrl = null;
                VideoCacheStore.Set(item.Code, new VideoCacheEntry
                {
                    code = item.Code,
                    state = "not_found",
                    checkedAtUtc = DateTime.UtcNow.ToString("o")
                });
            }
            else
            {
                item.JableMatched = false;
                item.JableMatchState = "error";
            }
            VideoCacheStore.Save();
        }

        public static JableVerifyStats VerifyAll(List<VideoItem> items, PushConfig cfg, WatchlistData wl, Action<int, int, string> onProgress, Action<string> log, bool forceRecheckNotFound, Action onBatchUpdated)
        {
            var stats = new JableVerifyStats();
            if (items == null || items.Count == 0) return stats;

            var toCheck = new List<VideoItem>();
            int total = items.Count;
            int done = 0;

            foreach (var it in items)
            {
                var cached = VideoCacheStore.Get(it.Code);
                if (cached != null && cached.state == "matched" && Program.IsSafeHttpUrl(cached.jableUrl))
                {
                    ApplyCacheToItem(it, cached);
                    stats.MatchedCount++;
                    stats.CachedCount++;
                    done++;
                }
                else if (!forceRecheckNotFound && VideoCacheStore.IsFreshNotFound(cached))
                {
                    ApplyCacheToItem(it, cached);
                    stats.NotFoundCount++;
                    stats.CachedCount++;
                    done++;
                }
                else
                {
                    if (cached != null) ApplyCacheToItem(it, cached);
                    it.JableMatchState = "pending";
                    it.JableMatched = false;
                    toCheck.Add(it);
                }
            }

            if (onProgress != null && done > 0)
                onProgress(done, total, "命中本地缓存 " + done + " 部");
            if (done > 0 && onBatchUpdated != null)
                onBatchUpdated();

            if (toCheck.Count == 0)
            {
                stats.ActiveEngine = "本地缓存";
                return stats;
            }

            // If user configured an official API (Serper / Brave), use it directly without wasting 6s probing Bing/DDG or extra credits
            List<SearchEngineKind> healthyEngines;
            bool hasConfiguredApi = cfg != null && !string.IsNullOrWhiteSpace(cfg.searchApiKey)
                && (string.Equals(cfg.searchApiProvider, "serper", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(cfg.searchApiProvider, "brave", StringComparison.OrdinalIgnoreCase));

            if (hasConfiguredApi)
            {
                var apiKind = string.Equals(cfg.searchApiProvider, "serper", StringComparison.OrdinalIgnoreCase)
                    ? SearchEngineKind.SerperApi
                    : SearchEngineKind.BraveApi;
                healthyEngines = new List<SearchEngineKind> { apiKind };
                stats.ActiveEngine = EngineDisplayName(apiKind);
                if (onProgress != null) onProgress(done, total, "直连 " + stats.ActiveEngine + " 核验中");
            }
            else
            {
                // Probe healthy free public search engine once (<= 6s parallel)
                if (onProgress != null) onProgress(done, total, "正在探测可用公开搜索引擎...");
                bool bingCn;
                string diag;
                healthyEngines = ProbeHealthyEngines(cfg, wl, out bingCn, out diag, log);
                stats.BingRedirectedToCn = bingCn;
                stats.DiagnosticSummary = diag;
                if (healthyEngines.Count == 0)
                {
                    stats.ProbeFailedAll = true;
                    stats.ActiveEngine = "无可用引擎";
                    foreach (var it in toCheck)
                    {
                        it.JableMatched = false;
                        it.JableMatchState = "error";
                        stats.ErrorCount++;
                    }
                    return stats;
                }
                stats.ActiveEngine = EngineDisplayName(healthyEngines[0]);
                if (onProgress != null) onProgress(done, total, "使用 " + stats.ActiveEngine + " 核验中");
            }

            var batches = new List<List<VideoItem>>();
            const int batchSize = 4;
            for (int i = 0; i < toCheck.Count; i += batchSize)
            {
                batches.Add(toCheck.Skip(i).Take(batchSize).ToList());
            }

            var lockObj = new object();
            int dirtyCount = 0;
            var sem = new SemaphoreSlim(6);
            var firstApiErr = "";
            var tasks = batches.Select(batch => Task.Run(() =>
            {
                sem.Wait();
                try
                {
                    string q = batch.Count == 1
                        ? "site:jable.tv \"" + batch[0].Code + "\""
                        : "site:jable.tv (" + string.Join(" OR ", batch.Select(x => "\"" + x.Code + "\"")) + ")";

                    bool ok;
                    int rawCnt;
                    string batchErr = "";
                    var hits = QueryWithHealthyEngines(healthyEngines, cfg, q, out ok, out rawCnt, msg => { if (string.IsNullOrEmpty(batchErr)) batchErr = msg; if (log != null) log(msg); });
                    if (!ok && !string.IsNullOrEmpty(batchErr))
                    {
                        lock (lockObj) { if (string.IsNullOrEmpty(firstApiErr)) firstApiErr = batchErr; }
                    }

                    bool batchHadMatch = false;
                    foreach (var it in batch)
                    {
                        var best = FindBestMatchForCode(hits, it.Code);

                        if (best == null && ok && batch.Count > 1 && rawCnt >= 8)
                        {
                            bool subOk;
                            int subRaw;
                            var subHits = QueryWithHealthyEngines(healthyEngines, cfg, "site:jable.tv \"" + it.Code + "\"", out subOk, out subRaw, log);
                            if (subOk) ok = true;
                            best = FindBestMatchForCode(subHits, it.Code);
                        }

                        bool shouldSaveNow = false;
                        lock (lockObj)
                        {
                            if (best != null)
                            {
                                ApplyMatchHit(it, best);
                                stats.MatchedCount++;
                                batchHadMatch = true;
                            }
                            else if (ok)
                            {
                                it.JableMatched = false;
                                it.JableMatchState = "not_found";
                                it.MatchedJableUrl = null;
                                var existing = VideoCacheStore.Get(it.Code) ?? new VideoCacheEntry { code = it.Code };
                                existing.state = "not_found";
                                existing.jableUrl = "";
                                existing.checkedAtUtc = DateTime.UtcNow.ToString("o");
                                VideoCacheStore.Set(it.Code, existing);
                                stats.NotFoundCount++;
                            }
                            else
                            {
                                it.JableMatched = false;
                                it.JableMatchState = "error";
                                stats.ErrorCount++;
                            }

                            done++;
                            dirtyCount++;
                            if (dirtyCount >= 12) { dirtyCount = 0; shouldSaveNow = true; }
                            if (onProgress != null) onProgress(done, total, stats.ActiveEngine + " · " + it.Code);
                        }
                        if (shouldSaveNow) VideoCacheStore.Save();
                    }

                    if (batchHadMatch && onBatchUpdated != null) onBatchUpdated();
                }
                finally
                {
                    sem.Release();
                }
            })).ToArray();

            Task.WaitAll(tasks);
            VideoCacheStore.Save();
            if (hasConfiguredApi)
            {
                var sbApi = new StringBuilder();
                sbApi.AppendLine("核验时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sbApi.AppendLine("当前引擎：" + stats.ActiveEngine + "（直连模式，已跳过免费引擎探测）");
                sbApi.AppendLine(string.Format("本次结果：请求 {0} 批，命中 {1} 部，未收录 {2} 部，失败 {3} 部（缓存命中 {4} 部）",
                    batches.Count, stats.MatchedCount, stats.NotFoundCount, stats.ErrorCount, stats.CachedCount));
                if (!string.IsNullOrEmpty(firstApiErr))
                    sbApi.AppendLine("异常信息：" + firstApiErr);
                stats.DiagnosticSummary = sbApi.ToString().Trim();
                try { File.WriteAllText(Program.ProbeLogPath, stats.DiagnosticSummary, new UTF8Encoding(false)); } catch { }
            }
            return stats;
        }
    }

    static class Translator
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern int LCMapStringW(uint Locale, uint dwMapFlags, string lpSrcStr, int cchSrc, StringBuilder lpDestStr, int cchDest);

        const uint LOCALE_ZH_CN = 0x0804;
        const uint LCMAP_SIMPLIFIED_CHINESE = 0x02000000;

        public static string ToSimplifiedChinese(string src)
        {
            if (string.IsNullOrEmpty(src)) return "";
            try
            {
                int len = LCMapStringW(LOCALE_ZH_CN, LCMAP_SIMPLIFIED_CHINESE, src, src.Length, null, 0);
                if (len <= 0) return src;
                var sb = new StringBuilder(len);
                int written = LCMapStringW(LOCALE_ZH_CN, LCMAP_SIMPLIFIED_CHINESE, src, src.Length, sb, len);
                return written > 0 ? sb.ToString(0, written) : src;
            }
            catch
            {
                return src;
            }
        }

        public static bool ContainsJapaneseKana(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= '\u3040' && c <= '\u309F') || (c >= '\u30A0' && c <= '\u30FF') || (c >= '\uFF66' && c <= '\uFF9D'))
                    return true;
            }
            return false;
        }

        public static bool ContainsCjk(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= '\u4E00' && c <= '\u9FFF') return true;
            }
            return false;
        }

        public static string TranslateToZhCn(string text, Action<string> log)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            string clean = Regex.Replace(text.Trim(), @"\r\n|\r", "\n");

            // Already Chinese without Japanese kana -> instant native TC->SC conversion
            if (!ContainsJapaneseKana(clean) && ContainsCjk(clean))
                return ToSimplifiedChinese(clean);

            var chunks = SplitChunks(clean, 850);
            var outSb = new StringBuilder();
            foreach (var chunk in chunks)
            {
                if (string.IsNullOrWhiteSpace(chunk)) continue;
                string translated = TranslateChunkGoogle(chunk, log);
                if (string.IsNullOrWhiteSpace(translated))
                    translated = TranslateChunkMyMemory(chunk, log);
                if (string.IsNullOrWhiteSpace(translated))
                    translated = chunk;

                if (outSb.Length > 0) outSb.Append("\n");
                outSb.Append(ToSimplifiedChinese(translated.Trim()));
            }
            return outSb.ToString().Trim();
        }

        static List<string> SplitChunks(string text, int maxLen)
        {
            var list = new List<string>();
            if (text.Length <= maxLen) { list.Add(text); return list; }
            int pos = 0;
            while (pos < text.Length)
            {
                int rem = text.Length - pos;
                if (rem <= maxLen) { list.Add(text.Substring(pos)); break; }
                int cut = text.LastIndexOfAny(new[] { '\n', '。', '！', '？', '.', '!', '?' }, pos + maxLen, Math.Min(maxLen, 300));
                if (cut <= pos) cut = pos + maxLen;
                else cut++;
                list.Add(text.Substring(pos, cut - pos));
                pos = cut;
            }
            return list;
        }

        static string TranslateChunkGoogle(string chunk, Action<string> log)
        {
            try
            {
                string url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=zh-CN&dt=t&q=" + Uri.EscapeDataString(chunk);
                string json = Fetcher.HttpGet(url, "", 5500);
                if (string.IsNullOrWhiteSpace(json)) return null;
                var js = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
                var root = js.DeserializeObject(json) as object[];
                if (root == null || root.Length == 0) return null;
                var sentences = root[0] as object[];
                if (sentences == null) return null;
                var sb = new StringBuilder();
                foreach (var segObj in sentences)
                {
                    var seg = segObj as object[];
                    if (seg != null && seg.Length > 0 && seg[0] != null)
                        sb.Append(Convert.ToString(seg[0]));
                }
                return sb.ToString();
            }
            catch (Exception ex)
            {
                if (log != null) log("Google 翻译失败: " + ex.Message);
                return null;
            }
        }

        static string TranslateChunkMyMemory(string chunk, Action<string> log)
        {
            try
            {
                string sub = chunk.Length > 420 ? chunk.Substring(0, 420) : chunk;
                string url = "https://api.mymemory.translated.net/get?q=" + Uri.EscapeDataString(sub) + "&langpair=ja|zh-CN";
                string json = Fetcher.HttpGet(url, "", 5500);
                if (string.IsNullOrWhiteSpace(json)) return null;
                var js = new JavaScriptSerializer();
                var root = js.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null || !root.ContainsKey("responseData")) return null;
                var rd = root["responseData"] as Dictionary<string, object>;
                if (rd == null || !rd.ContainsKey("translatedText")) return null;
                string txt = Convert.ToString(rd["translatedText"]);
                if (string.IsNullOrWhiteSpace(txt) || txt.IndexOf("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase) >= 0)
                    return null;
                return txt;
            }
            catch (Exception ex)
            {
                if (log != null) log("MyMemory 翻译失败: " + ex.Message);
                return null;
            }
        }
    }

    static class VideoEnricher
    {
        static readonly Regex RxDmmIntroDiv = new Regex(@"<div\b[^>]*class=""[^""]*mg-b20\s+lh4[^""]*""[^>]*>([\s\S]*?)</div>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxDmmIntroP = new Regex(@"<p\b[^>]*class=""[^""]*mg-b20[^""]*""[^>]*>([\s\S]*?)</p>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxMetaDesc = new Regex(@"<meta\b[^>]*name=""description""[^>]*content=""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxDmmStudio = new Regex(@"メーカー[：:]\s*</td>\s*<td[^>]*>([\s\S]*?)</td>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxDmmDuration = new Regex(@"収録時間[：:]\s*</td>\s*<td[^>]*>([\s\S]*?)</td>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxBr = new Regex(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static void FetchDmmDetailInfo(string detailUrl, out string synopsisJp, out string studio, out string duration, Action<string> log)
        {
            synopsisJp = "";
            studio = "";
            duration = "";
            if (string.IsNullOrWhiteSpace(detailUrl) || detailUrl.IndexOf("dmm.co.jp/mono/dvd/-/detail/", StringComparison.OrdinalIgnoreCase) < 0)
                return;

            try
            {
                string html = Fetcher.HttpGet(detailUrl, "age_check_done=1", 6000);
                if (string.IsNullOrEmpty(html)) return;

                var sm = RxDmmStudio.Match(html);
                if (sm.Success) studio = Fetcher.CleanText(sm.Groups[1].Value);

                var dm = RxDmmDuration.Match(html);
                if (dm.Success) duration = Fetcher.CleanText(dm.Groups[1].Value);

                string raw = "";
                var divM = RxDmmIntroDiv.Match(html);
                if (divM.Success)
                {
                    string inner = divM.Groups[1].Value;
                    var pm = RxDmmIntroP.Match(inner);
                    raw = pm.Success ? pm.Groups[1].Value : inner;
                }
                if (string.IsNullOrWhiteSpace(raw))
                {
                    var mm = RxMetaDesc.Match(html);
                    if (mm.Success) raw = mm.Groups[1].Value;
                }

                if (!string.IsNullOrWhiteSpace(raw))
                {
                    raw = Regex.Replace(raw, @"<p\b[^>]*class=""[^""]*caution[^""]*""[^>]*>[\s\S]*?</p>", "", RegexOptions.IgnoreCase);
                    raw = RxBr.Replace(raw, "\n");
                    raw = Regex.Replace(raw, @"<[^>]+>", " ");
                    raw = WebUtility.HtmlDecode(raw);
                    raw = Regex.Replace(raw, @"[ \t]+", " ");
                    raw = Regex.Replace(raw, @"\n\s*\n+", "\n").Trim();
                    raw = Regex.Replace(raw, @"^【FANZA\(ファンザ\)】[^\n。]*?DVD詳細ページ[。\s]*", "", RegexOptions.IgnoreCase).Trim();
                    raw = Regex.Replace(raw, @"※\s*配信方法によって収録内容が異なる場合があります[。\s]*", "").Trim();
                    if (raw.Length > 900) raw = raw.Substring(0, 900) + "...";
                    synopsisJp = raw;
                }
            }
            catch (Exception ex)
            {
                if (log != null) log("获取 DMM 影片简介失败: " + ex.Message);
            }
        }

        // Fast batch title translator: translates up to 10 Japanese titles in ONE HTTP call (~0.5s total)
        public static void BatchTranslateTitles(List<VideoItem> items, Action<string> log)
        {
            if (items == null || items.Count == 0) return;
            var needApi = new List<VideoItem>();

            foreach (var it in items)
            {
                if (!string.IsNullOrWhiteSpace(it.TitleZh)) continue;
                var cache = VideoCacheStore.Get(it.Code);
                if (cache != null && !string.IsNullOrWhiteSpace(cache.titleZh))
                {
                    it.TitleZh = cache.titleZh;
                    continue;
                }

                // Prefer Jable Chinese title directly (0 network calls!)
                if (!string.IsNullOrWhiteSpace(it.JableTitle)
                    && it.JableTitle.Length >= 4
                    && !Translator.ContainsJapaneseKana(it.JableTitle)
                    && Translator.ContainsCjk(it.JableTitle))
                {
                    it.TitleZh = Translator.ToSimplifiedChinese(it.JableTitle);
                    SaveTitleToCache(it);
                    continue;
                }

                string src = !string.IsNullOrWhiteSpace(it.Title) ? it.Title : (it.JableTitle ?? "");
                if (!string.IsNullOrWhiteSpace(src))
                {
                    if (!Translator.ContainsJapaneseKana(src) && Translator.ContainsCjk(src))
                    {
                        it.TitleZh = Translator.ToSimplifiedChinese(src);
                        SaveTitleToCache(it);
                    }
                    else
                    {
                        needApi.Add(it);
                    }
                }
            }

            if (needApi.Count == 0)
            {
                VideoCacheStore.Save();
                return;
            }

            // Batch 8 titles per request joined by newline (keeps URL compact & reliable)
            var batches = new List<List<VideoItem>>();
            const int batchSize = 8;
            for (int i = 0; i < needApi.Count; i += batchSize)
                batches.Add(needApi.Skip(i).Take(batchSize).ToList());

            var sem = new SemaphoreSlim(4);
            var tasks = batches.Select(batch => Task.Run(() =>
            {
                sem.Wait();
                try
                {
                    var lines = batch.Select(x => Regex.Replace((!string.IsNullOrWhiteSpace(x.Title) ? x.Title : (x.JableTitle ?? "")), @"[\r\n]+", " ").Trim()).ToList();
                    string joined = string.Join("\n", lines);
                    string translated = Translator.TranslateToZhCn(joined, log);
                    var outLines = string.IsNullOrWhiteSpace(translated)
                        ? new string[0]
                        : translated.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

                    if (outLines.Length == batch.Count)
                    {
                        for (int i = 0; i < batch.Count; i++)
                        {
                            if (!string.IsNullOrWhiteSpace(outLines[i]))
                            {
                                batch[i].TitleZh = outLines[i].Trim();
                                SaveTitleToCache(batch[i]);
                            }
                        }
                    }
                    else
                    {
                        // Line-count mismatch fallback: translate individually
                        for (int i = 0; i < batch.Count; i++)
                        {
                            string t = Translator.TranslateToZhCn(lines[i], log);
                            if (!string.IsNullOrWhiteSpace(t))
                            {
                                batch[i].TitleZh = t;
                                SaveTitleToCache(batch[i]);
                            }
                        }
                    }
                }
                finally
                {
                    sem.Release();
                }
            })).ToArray();

            Task.WaitAll(tasks);
            VideoCacheStore.Save();
        }

        static void SaveTitleToCache(VideoItem item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.TitleZh)) return;
            var cache = VideoCacheStore.Get(item.Code) ?? new VideoCacheEntry { code = item.Code };
            cache.titleZh = item.TitleZh;
            VideoCacheStore.Set(item.Code, cache);
        }

        public static void EnrichAndTranslateSingle(VideoItem item, bool forceRefresh, Action<string> log)
        {
            if (item == null) return;
            var cache = VideoCacheStore.Get(item.Code) ?? new VideoCacheEntry { code = item.Code };

            if (!forceRefresh && !string.IsNullOrWhiteSpace(cache.titleZh) && !string.IsNullOrWhiteSpace(cache.introZh))
            {
                item.TitleZh = cache.titleZh;
                item.IntroZh = cache.introZh;
                if (!string.IsNullOrWhiteSpace(cache.introJp)) item.IntroJp = cache.introJp;
                if (!string.IsNullOrWhiteSpace(cache.studio)) item.Studio = cache.studio;
                if (!string.IsNullOrWhiteSpace(cache.duration)) item.Duration = cache.duration;
                return;
            }

            // 1. Fetch official Japanese synopsis & metadata from DMM detail page if needed
            if (forceRefresh || string.IsNullOrWhiteSpace(item.IntroJp))
            {
                string syn, stu, dur;
                FetchDmmDetailInfo(item.DetailUrl, out syn, out stu, out dur, log);
                if (!string.IsNullOrWhiteSpace(syn)) item.IntroJp = syn;
                if (!string.IsNullOrWhiteSpace(stu)) item.Studio = stu;
                if (!string.IsNullOrWhiteSpace(dur)) item.Duration = dur;
            }

            // 2. Produce Simplified Chinese Title (prefer Jable's human-translated Chinese title if present & kana-free)
            string titleZh = "";
            if (!string.IsNullOrWhiteSpace(item.JableTitle)
                && item.JableTitle.Length >= 4
                && !Translator.ContainsJapaneseKana(item.JableTitle)
                && Translator.ContainsCjk(item.JableTitle))
            {
                titleZh = Translator.ToSimplifiedChinese(item.JableTitle);
            }
            if (string.IsNullOrWhiteSpace(titleZh))
            {
                string srcTitle = !string.IsNullOrWhiteSpace(item.Title) ? item.Title : (item.JableTitle ?? "");
                titleZh = Translator.TranslateToZhCn(srcTitle, log);
            }
            item.TitleZh = titleZh;

            // 3. Produce Simplified Chinese Introduction
            string introBody = "";
            if (!string.IsNullOrWhiteSpace(item.IntroJp) && item.IntroJp.Length >= 12)
            {
                introBody = Translator.TranslateToZhCn(item.IntroJp, log);
            }
            else if (!string.IsNullOrWhiteSpace(item.JableSnippet) && item.JableSnippet.Length >= 10)
            {
                introBody = Translator.TranslateToZhCn(item.JableSnippet, log);
            }

            var metaParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(item.Studio)) metaParts.Add("厂商：" + item.Studio);
            if (!string.IsNullOrWhiteSpace(item.Duration)) metaParts.Add("时长：" + item.Duration);
            if (item.HasChineseSub) metaParts.Add("版本：中文字幕");
            string metaLine = metaParts.Count > 0 ? ("【" + string.Join(" ｜ ", metaParts) + "】") : "";

            if (!string.IsNullOrWhiteSpace(introBody))
                item.IntroZh = string.IsNullOrEmpty(metaLine) ? introBody : (metaLine + "\n" + introBody);
            else if (!string.IsNullOrEmpty(metaLine))
                item.IntroZh = metaLine + "\n" + (titleZh ?? "");
            else
                item.IntroZh = titleZh ?? "";

            // 4. Persist to cache
            cache.titleZh = item.TitleZh;
            cache.introZh = item.IntroZh;
            if (!string.IsNullOrWhiteSpace(item.IntroJp)) cache.introJp = item.IntroJp;
            if (!string.IsNullOrWhiteSpace(item.Studio)) cache.studio = item.Studio;
            if (!string.IsNullOrWhiteSpace(item.Duration)) cache.duration = item.Duration;
            VideoCacheStore.Set(item.Code, cache);
        }

        public static void EnrichAndTranslateAll(List<VideoItem> items, bool onlyMatched, bool translateEnabled, Action<int, int, string> onProgress, Action<string> log)
        {
            if (items == null || items.Count == 0 || !translateEnabled) return;
            var targets = onlyMatched ? items.Where(x => x.JableMatched).ToList() : items.ToList();
            if (targets.Count == 0) return;

            int total = targets.Count;
            int done = 0;
            var lockObj = new object();
            var sem = new SemaphoreSlim(4);

            var tasks = targets.Select(it => Task.Run(() =>
            {
                sem.Wait();
                try
                {
                    EnrichAndTranslateSingle(it, false, log);
                    lock (lockObj)
                    {
                        done++;
                        if (onProgress != null) onProgress(done, total, it.Code);
                    }
                }
                finally
                {
                    sem.Release();
                }
            })).ToArray();

            Task.WaitAll(tasks);
            VideoCacheStore.Save();
        }
    }

    static class Pusher
    {
        public static string Push(PushConfig cfg, List<VideoItem> items)
        {
            if (cfg == null || cfg.channel == "none" || string.IsNullOrWhiteSpace(cfg.tokenOrUrl))
                return "未配置微信推送通道";

            string title = string.Format("J助手 发现 {0} 部新片 ({1})", items.Count, DateTime.Now.ToString("MM-dd"));
            var md = new StringBuilder();
            md.AppendLine(string.Format("### 发现 {0} 部 Top 20 女优新片", items.Count));
            md.AppendLine();
            foreach (var it in items.Take(30))
            {
                string subTag = it.HasChineseSub ? " [中字]" : "";
                md.AppendLine(string.Format("- **#{0} {1}** | `{2}`{3} ({4} {5})", it.ActressRank, it.ActressName, it.Code, subTag, it.StatusTag, it.ReleaseDate));
                md.AppendLine(string.Format("  {0}", it.DisplayTitle));
                string intro = (it.DisplayIntro ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                if (intro.Length > 0 && !string.Equals(intro, it.DisplayTitle, StringComparison.Ordinal))
                {
                    if (intro.Length > 120) intro = intro.Substring(0, 120) + "...";
                    md.AppendLine(string.Format("  简介：{0}", intro));
                }
                md.AppendLine(string.Format("  Jable: {0}", it.JableUrl));
            }
            if (items.Count > 30)
                md.AppendLine(string.Format("\n> 其余 {0} 部请查看本地 latest_report.html", items.Count - 30));

            var js = new JavaScriptSerializer();
            string url;
            string payload;
            string contentType = "application/json; charset=utf-8";

            if (cfg.channel == "pushplus")
            {
                url = "https://www.pushplus.plus/send";
                payload = js.Serialize(new
                {
                    token = cfg.tokenOrUrl.Trim(),
                    title = title,
                    content = md.ToString(),
                    template = "markdown"
                });
            }
            else if (cfg.channel == "serverchan")
            {
                url = "https://sctapi.ftqq.com/" + cfg.tokenOrUrl.Trim() + ".send";
                contentType = "application/x-www-form-urlencoded; charset=utf-8";
                payload = "title=" + Uri.EscapeDataString(title) + "&desp=" + Uri.EscapeDataString(md.ToString());
            }
            else if (cfg.channel == "wecom")
            {
                url = cfg.tokenOrUrl.Trim();
                payload = js.Serialize(new
                {
                    msgtype = "markdown",
                    markdown = new { content = md.ToString() }
                });
            }
            else
            {
                return "未知推送通道: " + cfg.channel;
            }

            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.Timeout = 12000;
            req.ContentType = contentType;
            byte[] bytes = Encoding.UTF8.GetBytes(payload);
            req.ContentLength = bytes.Length;
            using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }
    }

    static class ReportGenerator
    {
        static string Esc(string s) { return WebUtility.HtmlEncode(s ?? ""); }
        static string SafeHref(string url) { return Program.IsSafeHttpUrl(url) ? Esc(url) : "#"; }

        public static void GenerateHtml(List<VideoItem> items, int totalScanned, string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html><html lang='zh-CN'><head><meta charset='utf-8'>");
            sb.AppendLine("<title>J助手 新片报告</title>");
            sb.AppendLine("<style>");
            sb.AppendLine("body{font-family:'Microsoft YaHei UI',system-ui,sans-serif;background:#0f172a;color:#e2e8f0;margin:0;padding:24px;}");
            sb.AppendLine(".wrap{max-width:1160px;margin:0 auto;}");
            sb.AppendLine("h1{margin:0 0 8px;font-size:24px;color:#f8fafc;}");
            sb.AppendLine(".meta{color:#94a3b8;margin-bottom:20px;font-size:14px;}");
            sb.AppendLine(".grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(350px,1fr));gap:16px;}");
            sb.AppendLine(".card{background:#1e293b;border:1px solid #334155;border-radius:12px;overflow:hidden;display:flex;flex-direction:column;}");
            sb.AppendLine(".card-top{display:flex;gap:12px;padding:12px;}");
            sb.AppendLine(".cover{width:96px;height:132px;object-fit:cover;border-radius:6px;background:#0f172a;flex-shrink:0;}");
            sb.AppendLine(".info{flex:1;min-width:0;}");
            sb.AppendLine(".badge{display:inline-block;padding:2px 8px;border-radius:999px;font-size:11px;font-weight:600;margin-right:5px;margin-bottom:4px;}");
            sb.AppendLine(".b-new{background:#16a34a;color:#fff;} .b-old{background:#475569;color:#e2e8f0;} .b-res{background:#d97706;color:#fff;} .b-sub{background:#0284c7;color:#fff;} .b-jb{background:#7c3aed;color:#fff;}");
            sb.AppendLine(".code{font-family:Consolas,monospace;font-size:15px;font-weight:700;color:#38bdf8;}");
            sb.AppendLine(".actress{font-size:14px;color:#f472b6;font-weight:600;margin:4px 0;}");
            sb.AppendLine(".title{font-size:13.5px;color:#f1f5f9;font-weight:600;line-height:1.45;margin-bottom:4px;}");
            sb.AppendLine(".orig{font-size:11.5px;color:#64748b;line-height:1.35;margin-bottom:4px;}");
            sb.AppendLine(".intro{font-size:12.5px;color:#cbd5e1;line-height:1.5;background:#0f172a;border-radius:6px;padding:8px 10px;margin:0 12px 12px;white-space:pre-line;max-height:110px;overflow-y:auto;}");
            sb.AppendLine(".date{font-size:12px;color:#94a3b8;margin-top:4px;}");
            sb.AppendLine(".actions{display:flex;border-top:1px solid #334155;margin-top:auto;}");
            sb.AppendLine(".actions a{flex:1;text-align:center;padding:9px;text-decoration:none;font-size:13px;font-weight:600;color:#38bdf8;}");
            sb.AppendLine(".actions a:hover{background:#334155;} .actions a+a{border-left:1px solid #334155;color:#94a3b8;}");
            sb.AppendLine("</style></head><body><div class='wrap'>");
            sb.AppendLine("<h1>J助手 新片追踪报告</h1>");
            sb.AppendLine(string.Format("<div class='meta'>生成时间：{0} ｜ 当前展示 {1} 条（本次共扫描 {2} 条近期作品）</div>",
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), items.Count, totalScanned));
            sb.AppendLine("<div class='grid'>");
            foreach (var it in items)
            {
                string badgeCls = it.IsNew ? "b-new" : "b-old";
                string badgeTxt = it.IsNew ? "未看新片" : "已看过";
                sb.AppendLine("<div class='card'><div class='card-top'>");
                if (Program.IsSafeHttpUrl(it.CoverUrl))
                    sb.AppendLine(string.Format("<img class='cover' src='{0}' loading='lazy' alt='{1}'>", SafeHref(it.CoverUrl), Esc(it.Code)));
                sb.AppendLine("<div class='info'>");
                sb.Append("<div>");
                sb.AppendFormat("<span class='badge {0}'>{1}</span>", badgeCls, badgeTxt);
                if (it.JableMatched) sb.Append("<span class='badge b-jb'>Jable已收录</span>");
                if (it.HasChineseSub) sb.Append("<span class='badge b-sub'>中文字幕</span>");
                sb.AppendFormat("<span class='badge b-res'>{0}</span>", Esc(it.StatusTag));
                sb.AppendFormat("<span class='code'>{0}</span></div>", Esc(it.Code));
                sb.AppendLine();
                sb.AppendLine(string.Format("<div class='actress'>#{0} {1}</div>", it.ActressRank, Esc(it.ActressName)));
                sb.AppendLine(string.Format("<div class='title'>{0}</div>", Esc(it.DisplayTitle)));
                if (!string.IsNullOrWhiteSpace(it.Title) && !string.Equals(it.Title, it.DisplayTitle, StringComparison.Ordinal))
                    sb.AppendLine(string.Format("<div class='orig'>原题：{0}</div>", Esc(it.Title)));
                sb.AppendLine(string.Format("<div class='date'>发售/状态：{0} ｜ 来源：{1}</div>", Esc(it.ReleaseDate), Esc(it.Source)));
                sb.AppendLine("</div></div>");
                if (!string.IsNullOrWhiteSpace(it.DisplayIntro) && !string.Equals(it.DisplayIntro, it.DisplayTitle, StringComparison.Ordinal))
                    sb.AppendLine(string.Format("<div class='intro'>{0}</div>", Esc(it.DisplayIntro)));
                sb.AppendLine(string.Format("<div class='actions'><a href='{0}' target='_blank' rel='noopener noreferrer'>▶ 打开 Jable 观看</a><a href='{1}' target='_blank' rel='noopener noreferrer'>查看来源详情</a></div>",
                    SafeHref(it.JableUrl), SafeHref(it.DetailUrl)));
                sb.AppendLine("</div>");
            }
            sb.AppendLine("</div></div></body></html>");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
    }

    static class CoverImageCache
    {
        static readonly object CacheLock = new object();
        static readonly Dictionary<string, byte[]> BytesCache = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        static readonly Queue<string> CacheOrder = new Queue<string>();
        const int MaxCachedCovers = 120;
        static readonly Regex RxDmmSmall = new Regex(@"(p[st])(\.jpg)(?:$|\?)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxDetailCid = new Regex(@"cid=([a-z0-9_]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static List<string> BuildCandidateUrls(VideoItem it)
        {
            var list = new List<string>();
            if (it == null) return list;

            string raw = (it.CoverUrl ?? "").Trim();
            if (raw.StartsWith("//")) raw = "https:" + raw;

            if (Program.IsSafeHttpUrl(raw))
            {
                // Upgrade DMM small thumbnail (ps.jpg / pt.jpg) to HD jacket cover (pl.jpg) first, keeping original as fallback
                if (raw.IndexOf("dmm.co.jp", StringComparison.OrdinalIgnoreCase) >= 0 && RxDmmSmall.IsMatch(raw))
                {
                    string hd = RxDmmSmall.Replace(raw, "pl$2", 1);
                    if (!list.Contains(hd)) list.Add(hd);
                }
                if (!list.Contains(raw)) list.Add(raw);
            }

            if (!string.IsNullOrWhiteSpace(it.DetailUrl))
            {
                var m = RxDetailCid.Match(it.DetailUrl);
                if (m.Success)
                {
                    string cid = m.Groups[1].Value.Trim().ToLowerInvariant();
                    string pl = "https://pics.dmm.co.jp/mono/movie/adult/" + cid + "/" + cid + "pl.jpg";
                    string ps = "https://pics.dmm.co.jp/mono/movie/adult/" + cid + "/" + cid + "ps.jpg";
                    if (!list.Contains(pl)) list.Add(pl);
                    if (!list.Contains(ps)) list.Add(ps);
                }
            }
            return list;
        }

        public static bool TryGetCached(string key, out byte[] data)
        {
            data = null;
            if (string.IsNullOrWhiteSpace(key)) return false;
            lock (CacheLock)
            {
                return BytesCache.TryGetValue(key, out data) && data != null && data.Length > 0;
            }
        }

        public static byte[] FetchForVideo(VideoItem it, string cacheKey)
        {
            byte[] cached;
            if (TryGetCached(cacheKey, out cached)) return cached;

            var urls = BuildCandidateUrls(it);
            foreach (var url in urls)
            {
                byte[] bytes = DownloadImageBytes(url);
                if (bytes != null && CanDecode(bytes))
                {
                    if (!string.IsNullOrWhiteSpace(cacheKey))
                    {
                        lock (CacheLock)
                        {
                            if (!BytesCache.ContainsKey(cacheKey))
                            {
                                if (CacheOrder.Count >= MaxCachedCovers)
                                {
                                    string oldest = CacheOrder.Dequeue();
                                    BytesCache.Remove(oldest);
                                }
                                CacheOrder.Enqueue(cacheKey);
                            }
                            BytesCache[cacheKey] = bytes;
                        }
                    }
                    return bytes;
                }
            }
            return null;
        }

        public static Bitmap DecodeBitmap(byte[] data)
        {
            if (data == null || data.Length < 64) return null;
            try
            {
                using (var ms = new MemoryStream(data))
                using (var img = Image.FromStream(ms))
                {
                    return new Bitmap(img);
                }
            }
            catch
            {
                return null;
            }
        }

        static bool CanDecode(byte[] data)
        {
            using (var bmp = DecodeBitmap(data))
            {
                return bmp != null && bmp.Width > 16 && bmp.Height > 16;
            }
        }

        static byte[] DownloadImageBytes(string url)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                req.KeepAlive = true;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
                // Request JPEG/PNG so CDNs don't serve WebP/AVIF unsupported by .NET 4.x GDI+
                req.Accept = "image/jpeg,image/png,image/gif,*/*;q=0.8";
                if (url.IndexOf("dmm.co.jp", StringComparison.OrdinalIgnoreCase) >= 0)
                    req.Referer = "https://www.dmm.co.jp/";
                else if (url.IndexOf("av-wiki.net", StringComparison.OrdinalIgnoreCase) >= 0)
                    req.Referer = "https://av-wiki.net/";

                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    if ((int)resp.StatusCode < 200 || (int)resp.StatusCode >= 300) return null;
                    using (var s = resp.GetResponseStream())
                    using (var ms = new MemoryStream())
                    {
                        if (s == null) return null;
                        byte[] buf = new byte[16384];
                        int n;
                        int total = 0;
                        const int maxBytes = 8 * 1024 * 1024;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            total += n;
                            if (total > maxBytes) return null;
                            ms.Write(buf, 0, n);
                        }
                        return ms.ToArray();
                    }
                }
            }
            catch
            {
                return null;
            }
        }
    }

    static class AppTheme
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
        const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        public static bool IsDark { get; private set; }

        public static Color WindowBg { get { return IsDark ? Color.FromArgb(15, 23, 42) : Color.FromArgb(248, 250, 252); } }
        public static Color SurfaceBg { get { return IsDark ? Color.FromArgb(30, 41, 59) : Color.White; } }
        public static Color SubPanelBg { get { return IsDark ? Color.FromArgb(22, 32, 50) : Color.FromArgb(241, 245, 249); } }
        public static Color AltRowBg { get { return IsDark ? Color.FromArgb(24, 34, 52) : Color.FromArgb(248, 250, 252); } }
        public static Color InputBg { get { return IsDark ? Color.FromArgb(15, 23, 42) : Color.White; } }
        public static Color CoverBg { get { return IsDark ? Color.FromArgb(2, 6, 23) : Color.FromArgb(15, 23, 42); } }
        public static Color TextPrimary { get { return IsDark ? Color.FromArgb(248, 250, 252) : Color.FromArgb(15, 23, 42); } }
        public static Color TextBody { get { return IsDark ? Color.FromArgb(226, 232, 240) : Color.FromArgb(51, 65, 85); } }
        public static Color TextMuted { get { return IsDark ? Color.FromArgb(148, 163, 184) : Color.FromArgb(100, 116, 139); } }
        public static Color Border { get { return IsDark ? Color.FromArgb(51, 65, 85) : Color.FromArgb(203, 213, 225); } }
        public static Color GridLine { get { return IsDark ? Color.FromArgb(51, 65, 85) : Color.FromArgb(226, 232, 240); } }
        public static Color GridHeaderBg { get { return IsDark ? Color.FromArgb(11, 17, 32) : Color.FromArgb(30, 41, 59); } }
        public static Color GridHeaderFg { get { return IsDark ? Color.FromArgb(226, 232, 240) : Color.White; } }
        public static Color GridSelBg { get { return IsDark ? Color.FromArgb(30, 64, 175) : Color.FromArgb(219, 234, 254); } }
        public static Color GridSelFg { get { return IsDark ? Color.White : Color.FromArgb(15, 23, 42); } }
        public static Color BtnNeutralBg { get { return IsDark ? Color.FromArgb(51, 65, 85) : Color.FromArgb(241, 245, 249); } }
        public static Color BtnNeutralFg { get { return IsDark ? Color.FromArgb(241, 245, 249) : Color.FromArgb(30, 41, 59); } }
        public static Color BtnCardBg { get { return IsDark ? Color.FromArgb(30, 41, 59) : Color.White; } }
        public static Color AccentPrimary { get { return IsDark ? Color.FromArgb(59, 130, 246) : Color.FromArgb(37, 99, 235); } }
        public static Color AccentGreen { get { return Color.FromArgb(16, 185, 129); } }
        public static Color BadgeSubFg { get { return IsDark ? Color.FromArgb(56, 189, 248) : Color.FromArgb(2, 132, 199); } }
        public static Color BadgeNewFg { get { return IsDark ? Color.FromArgb(74, 222, 128) : Color.FromArgb(22, 163, 74); } }
        public static Color CodeAccentFg { get { return IsDark ? Color.FromArgb(96, 165, 250) : Color.FromArgb(37, 99, 235); } }

        static AppTheme()
        {
            Refresh();
        }

        public static bool Refresh()
        {
            bool dark = false;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val is int) dark = ((int)val) == 0;
                    }
                }
            }
            catch { }
            bool changed = (dark != IsDark);
            IsDark = dark;
            return changed;
        }

        public static void ApplyTitleBar(Form form)
        {
            if (form == null || !form.IsHandleCreated) return;
            try
            {
                int dark = IsDark ? 1 : 0;
                if (DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int)) != 0)
                    DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref dark, sizeof(int));
            }
            catch { }
        }
    }

    static class UiScale
    {
        public static float Factor { get; private set; }
        static UiScale()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
                Factor = Math.Max(1.0f, g.DpiX / 96f);
        }
        public static int S(int px) { return (int)Math.Round(px * Factor); }
        public static Padding P(int l, int t, int r, int b) { return new Padding(S(l), S(t), S(r), S(b)); }
        public static Size Sz(int w, int h) { return new Size(S(w), S(h)); }
    }

    public class MainForm : Form
    {
        Button btnCheck, btnMarkSeen, btnPush, btnEngine, btnReport, btnEditList, btnSchedule;
        Button btnTabTop20, btnTabRookies;
        Button btnDetailPlay, btnToggleLang, btnDetailCopyCode;
        CheckBox chkOnlyNew, chkOnlyJable, chkUpcoming;
        TextBox txtFilter, txtDetailIntro;
        ProgressBar progressBar;
        Label lblStatus, lblDetailHeader, lblDetailMeta, lblCoverHint, lblSearch;
        PictureBox picDetailCover;
        Panel detailPanel, coverFrame, detailInfoHeader, bottomPanel;
        FlowLayoutPanel topPanel, modulePanel, filterPanel, detailActionBar;
        SplitContainer mainSplit;
        ToolTip statusTip;
        DataGridView grid;

        WatchlistData watchlist;
        PushConfig config;
        List<VideoItem> top20Items = new List<VideoItem>();
        List<VideoItem> rookieItems = new List<VideoItem>();
        List<VideoItem> allItems = new List<VideoItem>();
        int activeModule = 0; // 0 = 顶级施法材料, 1 = 强力新晋法师
        bool rookieLoaded = false;
        bool isRunning = false;
        bool showOriginalJp = false;
        int bgEnrichSeq = 0;
        int coverLoadSeq = 0;
        string currentCoverKey = "";
        byte[] currentCoverBytes = null;
        string lastProbeDiag = "";
        readonly HashSet<string> loadingIntroCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public MainForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            Text = "J助手";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Size = UiScale.Sz(1240, 790);
            MinimumSize = UiScale.Sz(920, 580);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9.5f);
            AppTheme.Refresh();
            BackColor = AppTheme.WindowBg;

            watchlist = Program.LoadWatchlist();
            config = Program.LoadConfig();

            BuildUI();
            ApplyTheme();
            HandleCreated += (s, e) => AppTheme.ApplyTitleBar(this);
            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;

            UpdateStatus(string.Format("就绪：已加载 {0} 位女优，已去重 {1} 个历史番号。正在自动启动检查...", watchlist.top20.Count, watchlist.seenVideoCodes.Count));
            Shown += async (s, e) =>
            {
                AppTheme.ApplyTitleBar(this);
                await RunCheckAsync();
            };
        }

        void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (AppTheme.Refresh())
            {
                try { BeginInvoke((Action)(() => ApplyTheme())); } catch { }
            }
        }

        void BuildUI()
        {
            topPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = UiScale.P(10, 7, 10, 5),
                BackColor = AppTheme.SurfaceBg,
                WrapContents = true
            };

            btnCheck = MakeButton("立即检查新片", AppTheme.AccentPrimary, Color.White);
            btnCheck.MinimumSize = UiScale.Sz(0, 32);
            btnCheck.Padding = UiScale.P(12, 4, 12, 4);
            btnCheck.Click += async (s, e) => await RunCheckAsync();

            btnMarkSeen = MakeButton("标记新片为已推送", AppTheme.AccentGreen, Color.White);
            btnMarkSeen.MinimumSize = UiScale.Sz(0, 32);
            btnMarkSeen.Padding = UiScale.P(12, 4, 12, 4);
            btnMarkSeen.Enabled = false;
            btnMarkSeen.Click += (s, e) => MarkAllNewAsSeen();

            btnPush = MakeButton("微信推送配置/发送", AppTheme.BtnNeutralBg, AppTheme.BtnNeutralFg);
            btnPush.MinimumSize = UiScale.Sz(0, 32);
            btnPush.Padding = UiScale.P(10, 4, 10, 4);
            btnPush.Click += (s, e) => OpenPushDialog();

            btnEngine = MakeButton("索引引擎/诊断", AppTheme.BtnNeutralBg, AppTheme.BtnNeutralFg);
            btnEngine.MinimumSize = UiScale.Sz(0, 32);
            btnEngine.Padding = UiScale.P(10, 4, 10, 4);
            btnEngine.Click += async (s, e) => await OpenSearchEngineDialogAsync();

            btnReport = MakeButton("打开网页报告", AppTheme.BtnNeutralBg, AppTheme.BtnNeutralFg);
            btnReport.MinimumSize = UiScale.Sz(0, 32);
            btnReport.Padding = UiScale.P(10, 4, 10, 4);
            btnReport.Click += (s, e) => OpenHtmlReport();

            btnEditList = MakeButton("自定义女优名单", AppTheme.BtnNeutralBg, AppTheme.BtnNeutralFg);
            btnEditList.MinimumSize = UiScale.Sz(0, 32);
            btnEditList.Padding = UiScale.P(10, 4, 10, 4);
            btnEditList.Click += async (s, e) => await OpenManageActressesDialogAsync();

            btnSchedule = MakeButton("本机每天20:00定时", AppTheme.BtnNeutralBg, AppTheme.BtnNeutralFg);
            btnSchedule.MinimumSize = UiScale.Sz(0, 32);
            btnSchedule.Padding = UiScale.P(10, 4, 10, 4);
            btnSchedule.Click += (s, e) => ToggleWindowsSchedule();

            topPanel.Controls.AddRange(new Control[] { btnCheck, btnMarkSeen, btnPush, btnEngine, btnReport, btnEditList, btnSchedule });

            modulePanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = UiScale.P(6, 5, 6, 4),
                BackColor = AppTheme.WindowBg,
                WrapContents = true
            };

            btnTabTop20 = MakeButton("★ 顶级施法材料", AppTheme.AccentPrimary, Color.White);
            btnTabTop20.MinimumSize = UiScale.Sz(0, 30);
            btnTabTop20.Padding = UiScale.P(10, 3, 10, 3);
            btnTabTop20.Margin = UiScale.P(0, 0, 6, 2);
            btnTabTop20.Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold);
            btnTabTop20.Click += async (s, e) => await SwitchModuleAsync(0);

            btnTabRookies = MakeButton("✦ 强力新晋法师", AppTheme.BtnCardBg, AppTheme.TextBody);
            btnTabRookies.MinimumSize = UiScale.Sz(0, 30);
            btnTabRookies.Padding = UiScale.P(10, 3, 10, 3);
            btnTabRookies.Margin = UiScale.P(0, 0, 0, 2);
            btnTabRookies.Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold);
            btnTabRookies.Click += async (s, e) => await SwitchModuleAsync(1);

            modulePanel.Controls.AddRange(new Control[] { btnTabTop20, btnTabRookies });

            filterPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = UiScale.P(6, 4, 6, 4),
                BackColor = AppTheme.SubPanelBg,
                WrapContents = true
            };

            var compactFont = new Font("Microsoft YaHei UI", 8.8f);
            chkOnlyNew = new CheckBox { Text = "未看", Checked = true, AutoSize = true, Font = compactFont, Margin = UiScale.P(0, 3, 8, 2) };
            chkOnlyNew.CheckedChanged += async (s, e) =>
            {
                RefreshGrid();
                if (!chkOnlyNew.Checked && chkOnlyJable.Checked && !isRunning)
                {
                    await VerifyPendingItemsAsync();
                }
            };

            chkOnlyJable = new CheckBox { Text = "已收录", Checked = config.onlyJableMatched, AutoSize = true, Font = compactFont, ForeColor = AppTheme.CodeAccentFg, Margin = UiScale.P(0, 3, 8, 2) };
            chkOnlyJable.CheckedChanged += (s, e) =>
            {
                config.onlyJableMatched = chkOnlyJable.Checked;
                Program.SaveConfig(config);
                RefreshGrid();
            };

            chkUpcoming = new CheckBox { Text = "预约", Checked = config.includeUpcoming, AutoSize = true, Font = compactFont, Margin = UiScale.P(0, 3, 8, 2) };
            chkUpcoming.CheckedChanged += (s, e) => { config.includeUpcoming = chkUpcoming.Checked; Program.SaveConfig(config); };

            lblSearch = new Label { Text = "筛选:", AutoSize = true, Font = compactFont, Margin = UiScale.P(0, 4, 2, 2) };
            txtFilter = new TextBox { Width = UiScale.S(82), Font = compactFont, Margin = UiScale.P(0, 1, 0, 1) };
            txtFilter.TextChanged += (s, e) => RefreshGrid();

            filterPanel.Controls.AddRange(new Control[] { chkOnlyNew, chkOnlyJable, chkUpcoming, lblSearch, txtFilter });

            grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = AppTheme.SurfaceBg,
                BorderStyle = BorderStyle.None,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                GridColor = AppTheme.GridLine,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                ReadOnly = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight = UiScale.S(32),
                AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = AppTheme.AltRowBg,
                    Padding = UiScale.P(4, 3, 4, 3)
                }
            };
            grid.RowTemplate.Height = UiScale.S(32);
            grid.DefaultCellStyle = new DataGridViewCellStyle
            {
                Font = new Font("Microsoft YaHei UI", 8.8f),
                BackColor = AppTheme.SurfaceBg,
                ForeColor = AppTheme.TextBody,
                SelectionBackColor = AppTheme.GridSelBg,
                SelectionForeColor = AppTheme.GridSelFg,
                Padding = UiScale.P(4, 3, 4, 3),
                Alignment = DataGridViewContentAlignment.MiddleLeft
            };
            grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = AppTheme.GridHeaderBg,
                ForeColor = AppTheme.GridHeaderFg,
                Font = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold),
                Padding = UiScale.P(4, 3, 4, 3),
                Alignment = DataGridViewContentAlignment.MiddleLeft
            };
            grid.EnableHeadersVisualStyles = false;

            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "NewTag", HeaderText = "状态", FillWeight = 22 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Actress", HeaderText = "女优", FillWeight = 33 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Code", HeaderText = "番号", FillWeight = 26 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ReleaseDate", HeaderText = "发售", FillWeight = 19 });

            grid.CellDoubleClick += (s, e) =>
            {
                if (e.RowIndex < 0) return;
                var it = grid.Rows[e.RowIndex].Tag as VideoItem;
                if (it != null) OpenUrl(it.JableUrl);
            };

            grid.SelectionChanged += (s, e) => UpdateDetailPanel();

            var ctx = new ContextMenuStrip { Font = new Font("Microsoft YaHei UI", 9.5f) };
            ctx.Items.Add("▶ 在浏览器打开 Jable 观看", null, (s, e) => { var it = SelectedItem(); if (it != null) OpenUrl(it.JableUrl); });
            ctx.Items.Add("打开 DMM / AV-Wiki 详情页", null, (s, e) => { var it = SelectedItem(); if (it != null) OpenUrl(it.DetailUrl); });
            ctx.Items.Add("复制番号", null, (s, e) => { var it = SelectedItem(); if (it != null) Clipboard.SetText(it.Code); });
            ctx.Items.Add("复制 Jable 链接", null, (s, e) => { var it = SelectedItem(); if (it != null) Clipboard.SetText(it.JableUrl); });
            ctx.Items.Add("标记该番号为已看（加入去重）", null, (s, e) =>
            {
                var it = SelectedItem();
                if (it != null)
                {
                    if (!watchlist.seenVideoCodes.Contains(it.Code, StringComparer.OrdinalIgnoreCase))
                        watchlist.seenVideoCodes.Add(it.Code);
                    Program.SaveWatchlist(watchlist);
                    it.IsNew = false;
                    RefreshGrid();
                    UpdateStatus("已将 " + it.Code + " 加入已看去重列表。");
                }
            });
            ctx.Items.Add(new ToolStripSeparator());
            ctx.Items.Add("重新核验 Jable 并重新翻译此影片", null, async (s, e) => await ReverifySelectedAsync());
            ctx.Items.Add("清除「未收录」缓存并重新扫描", null, async (s, e) =>
            {
                if (isRunning) return;
                VideoCacheStore.ClearNotFound();
                await RunCheckAsync();
            });
            grid.ContextMenuStrip = ctx;

            // Master-Detail Split Layout: Left = Compact tabs+filters+4-col list, Right = Maximized Cover + Deduplicated Intro + Play
            mainSplit = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                BackColor = AppTheme.GridLine,
                SplitterWidth = UiScale.S(4)
            };
            mainSplit.Panel1.BackColor = AppTheme.SurfaceBg;
            mainSplit.Panel2.BackColor = AppTheme.WindowBg;
            // Dock order inside Panel1: Fill first, then inner Top (filterPanel), then outer Top (modulePanel)
            mainSplit.Panel1.Controls.Add(grid);
            mainSplit.Panel1.Controls.Add(filterPanel);
            mainSplit.Panel1.Controls.Add(modulePanel);

            detailPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = AppTheme.WindowBg,
                Padding = UiScale.P(10, 6, 10, 6)
            };

            coverFrame = new Panel
            {
                Dock = DockStyle.Top,
                Height = UiScale.S(480),
                Margin = Padding.Empty,
                Padding = new Padding(1),
                BackColor = AppTheme.Border
            };
            detailPanel.Resize += (s, e) =>
            {
                int availH = detailPanel.ClientSize.Height;
                if (availH > UiScale.S(320))
                {
                    // Reserve compact space for title/meta (50) + intro (~86) + buttons (38) + padding (14) = ~188px, giving ALL remaining height to cover image
                    int reserved = UiScale.S(188);
                    int minH = UiScale.S(220);
                    int targetH = Math.Max(minH, availH - reserved);
                    coverFrame.Height = targetH;
                }
            };
            picDetailCover = new PictureBox
            {
                Dock = DockStyle.Fill,
                BackColor = AppTheme.CoverBg,
                SizeMode = PictureBoxSizeMode.Zoom,
                Cursor = Cursors.Hand
            };
            lblCoverHint = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.Transparent,
                ForeColor = AppTheme.TextMuted,
                Font = new Font("Microsoft YaHei UI", 10f),
                Text = "封面预览（选中左侧任意影片加载高清封面）"
            };
            picDetailCover.Controls.Add(lblCoverHint);
            picDetailCover.Click += (s, e) => ShowCoverLightbox();
            coverFrame.Controls.Add(picDetailCover);

            detailInfoHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = UiScale.S(50),
                Padding = UiScale.P(0, 5, 0, 2),
                BackColor = Color.Transparent
            };

            lblDetailHeader = new Label
            {
                Dock = DockStyle.Top,
                Height = UiScale.S(25),
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Microsoft YaHei UI", 11.2f, FontStyle.Bold),
                ForeColor = AppTheme.TextPrimary,
                AutoEllipsis = true,
                Text = "点击左侧列表任意影片查看详情"
            };

            lblDetailMeta = new Label
            {
                Dock = DockStyle.Bottom,
                Height = UiScale.S(18),
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Microsoft YaHei UI", 8.6f),
                ForeColor = AppTheme.TextMuted,
                AutoEllipsis = true,
                Text = ""
            };
            detailInfoHeader.Controls.Add(lblDetailHeader);
            detailInfoHeader.Controls.Add(lblDetailMeta);

            detailActionBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = UiScale.S(38),
                Padding = UiScale.P(0, 5, 0, 0),
                BackColor = Color.Transparent,
                WrapContents = false
            };

            btnDetailPlay = MakeButton("▶ 浏览器打开 Jable 播放", AppTheme.AccentPrimary, Color.White);
            btnDetailPlay.MinimumSize = UiScale.Sz(0, 30);
            btnDetailPlay.Padding = UiScale.P(14, 3, 14, 3);
            btnDetailPlay.Margin = UiScale.P(0, 0, 8, 0);
            btnDetailPlay.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            btnDetailPlay.Enabled = false;
            btnDetailPlay.Click += (s, e) => { var it = SelectedItem(); if (it != null) OpenUrl(it.JableUrl); };

            btnToggleLang = MakeButton("查看日文原文", AppTheme.BtnCardBg, AppTheme.TextBody);
            btnToggleLang.MinimumSize = UiScale.Sz(0, 30);
            btnToggleLang.Padding = UiScale.P(10, 3, 10, 3);
            btnToggleLang.Margin = UiScale.P(0, 0, 8, 0);
            btnToggleLang.FlatAppearance.BorderSize = 1;
            btnToggleLang.Click += (s, e) =>
            {
                showOriginalJp = !showOriginalJp;
                btnToggleLang.Text = showOriginalJp ? "切换中文译文" : "查看日文原文";
                UpdateDetailPanel();
            };

            btnDetailCopyCode = MakeButton("复制番号", AppTheme.BtnCardBg, AppTheme.TextBody);
            btnDetailCopyCode.MinimumSize = UiScale.Sz(0, 30);
            btnDetailCopyCode.Padding = UiScale.P(10, 3, 10, 3);
            btnDetailCopyCode.Margin = Padding.Empty;
            btnDetailCopyCode.FlatAppearance.BorderSize = 1;
            btnDetailCopyCode.Enabled = false;
            btnDetailCopyCode.Click += (s, e) =>
            {
                var it = SelectedItem();
                if (it != null && !string.IsNullOrWhiteSpace(it.Code))
                {
                    Clipboard.SetText(it.Code);
                    UpdateStatus("已复制番号：" + it.Code);
                }
            };

            detailActionBar.Controls.Add(btnDetailPlay);
            detailActionBar.Controls.Add(btnToggleLang);
            detailActionBar.Controls.Add(btnDetailCopyCode);

            txtDetailIntro = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = AppTheme.InputBg,
                ForeColor = AppTheme.TextBody,
                Font = new Font("Microsoft YaHei UI", 11.2f),
                Text = "选中左侧任意影片后，这里会展示高清封面、中文简介与一键播放按钮。"
            };

            // Dock order inside detailPanel: Fill first, then Top/Bottom inner-to-outer
            detailPanel.Controls.Add(txtDetailIntro);
            detailPanel.Controls.Add(detailInfoHeader);
            detailPanel.Controls.Add(coverFrame);
            detailPanel.Controls.Add(detailActionBar);
            mainSplit.Panel2.Controls.Add(detailPanel);

            bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = UiScale.S(38), BackColor = AppTheme.SurfaceBg, Padding = UiScale.P(12, 6, 12, 6) };
            progressBar = new ProgressBar { Dock = DockStyle.Right, Width = UiScale.S(160), Style = ProgressBarStyle.Continuous };
            statusTip = new ToolTip { AutomaticDelay = 200, AutoPopDelay = 12000 };
            statusTip.SetToolTip(picDetailCover, "点击查看大图封面");
            lblStatus = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Cursor = Cursors.Hand,
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = AppTheme.TextMuted
            };
            lblStatus.Click += async (s, e) => await OpenSearchEngineDialogAsync();
            bottomPanel.Controls.Add(lblStatus);
            bottomPanel.Controls.Add(progressBar);

            Controls.Add(mainSplit);
            Controls.Add(topPanel);
            Controls.Add(bottomPanel);
            UpdateModuleTabStyles();

            Shown += (s, e) =>
            {
                try
                {
                    int w = mainSplit.Width;
                    if (w > UiScale.S(680))
                    {
                        mainSplit.Panel1MinSize = UiScale.S(290);
                        mainSplit.Panel2MinSize = UiScale.S(420);
                        int target = (int)(w * 0.34);
                        int clamped = Math.Max(mainSplit.Panel1MinSize, Math.Min(w - mainSplit.Panel2MinSize - mainSplit.SplitterWidth, target));
                        mainSplit.SplitterDistance = clamped;
                    }
                }
                catch { }
            };
        }

        void ApplyTheme()
        {
            BackColor = AppTheme.WindowBg;
            ForeColor = AppTheme.TextPrimary;
            if (topPanel != null) topPanel.BackColor = AppTheme.SurfaceBg;
            if (modulePanel != null) modulePanel.BackColor = AppTheme.WindowBg;
            if (filterPanel != null) filterPanel.BackColor = AppTheme.SubPanelBg;
            if (bottomPanel != null) bottomPanel.BackColor = AppTheme.SurfaceBg;
            if (mainSplit != null)
            {
                mainSplit.BackColor = AppTheme.GridLine;
                mainSplit.Panel1.BackColor = AppTheme.SurfaceBg;
                mainSplit.Panel2.BackColor = AppTheme.WindowBg;
            }
            if (detailPanel != null) detailPanel.BackColor = AppTheme.WindowBg;
            if (coverFrame != null) coverFrame.BackColor = AppTheme.Border;
            if (picDetailCover != null) picDetailCover.BackColor = AppTheme.CoverBg;
            if (lblCoverHint != null) lblCoverHint.ForeColor = AppTheme.TextMuted;
            if (lblDetailHeader != null) lblDetailHeader.ForeColor = AppTheme.TextPrimary;
            if (lblDetailMeta != null) lblDetailMeta.ForeColor = AppTheme.TextMuted;
            if (lblStatus != null) lblStatus.ForeColor = AppTheme.TextMuted;
            if (lblSearch != null) lblSearch.ForeColor = AppTheme.TextBody;
            if (chkOnlyNew != null) chkOnlyNew.ForeColor = AppTheme.TextBody;
            if (chkOnlyJable != null) chkOnlyJable.ForeColor = AppTheme.CodeAccentFg;
            if (chkUpcoming != null) chkUpcoming.ForeColor = AppTheme.TextBody;
            if (txtFilter != null)
            {
                txtFilter.BackColor = AppTheme.InputBg;
                txtFilter.ForeColor = AppTheme.TextPrimary;
            }
            if (txtDetailIntro != null)
            {
                txtDetailIntro.BackColor = AppTheme.InputBg;
                txtDetailIntro.ForeColor = AppTheme.TextBody;
            }

            if (btnCheck != null) { btnCheck.BackColor = AppTheme.AccentPrimary; btnCheck.ForeColor = Color.White; }
            if (btnMarkSeen != null) { btnMarkSeen.BackColor = AppTheme.AccentGreen; btnMarkSeen.ForeColor = Color.White; }
            if (btnDetailPlay != null) { btnDetailPlay.BackColor = AppTheme.AccentPrimary; btnDetailPlay.ForeColor = Color.White; }

            foreach (var b in new[] { btnPush, btnEngine, btnReport, btnEditList, btnSchedule })
            {
                if (b == null) continue;
                b.BackColor = AppTheme.BtnNeutralBg;
                b.ForeColor = AppTheme.BtnNeutralFg;
                b.FlatAppearance.BorderColor = AppTheme.Border;
                b.FlatAppearance.BorderSize = 1;
            }
            foreach (var b in new[] { btnToggleLang, btnDetailCopyCode })
            {
                if (b == null) continue;
                b.BackColor = AppTheme.BtnCardBg;
                b.ForeColor = AppTheme.TextBody;
                b.FlatAppearance.BorderColor = AppTheme.Border;
                b.FlatAppearance.BorderSize = 1;
            }

            if (grid != null)
            {
                grid.BackgroundColor = AppTheme.SurfaceBg;
                grid.GridColor = AppTheme.GridLine;
                grid.DefaultCellStyle.BackColor = AppTheme.SurfaceBg;
                grid.DefaultCellStyle.ForeColor = AppTheme.TextBody;
                grid.DefaultCellStyle.SelectionBackColor = AppTheme.GridSelBg;
                grid.DefaultCellStyle.SelectionForeColor = AppTheme.GridSelFg;
                grid.AlternatingRowsDefaultCellStyle.BackColor = AppTheme.AltRowBg;
                grid.AlternatingRowsDefaultCellStyle.ForeColor = AppTheme.TextBody;
                grid.ColumnHeadersDefaultCellStyle.BackColor = AppTheme.GridHeaderBg;
                grid.ColumnHeadersDefaultCellStyle.ForeColor = AppTheme.GridHeaderFg;
            }

            UpdateModuleTabStyles();
            AppTheme.ApplyTitleBar(this);
            if (grid != null && grid.Rows.Count > 0) RefreshGrid();
        }

        void UpdateModuleTabStyles()
        {
            if (btnTabTop20 == null || btnTabRookies == null) return;
            bool isRookie = activeModule == 1;
            btnTabTop20.BackColor = isRookie ? AppTheme.BtnCardBg : AppTheme.AccentPrimary;
            btnTabTop20.ForeColor = isRookie ? AppTheme.TextBody : Color.White;
            btnTabTop20.FlatAppearance.BorderColor = AppTheme.Border;
            btnTabTop20.FlatAppearance.BorderSize = isRookie ? 1 : 0;

            btnTabRookies.BackColor = isRookie ? AppTheme.AccentGreen : AppTheme.BtnCardBg;
            btnTabRookies.ForeColor = isRookie ? Color.White : AppTheme.TextBody;
            btnTabRookies.FlatAppearance.BorderColor = AppTheme.Border;
            btnTabRookies.FlatAppearance.BorderSize = isRookie ? 0 : 1;
        }

        async Task SwitchModuleAsync(int moduleIdx)
        {
            if (moduleIdx == activeModule) return;
            if (isRunning)
            {
                MessageBox.Show("当前正在扫描中，请等待本次扫描完成后再切换模块。", "提示");
                return;
            }
            activeModule = moduleIdx;
            allItems = activeModule == 1 ? rookieItems : top20Items;
            UpdateModuleTabStyles();
            RefreshGrid();
            var visibleNew = allItems.Where(x => x.IsNew && (!chkOnlyJable.Checked || x.JableMatched)).ToList();
            btnMarkSeen.Enabled = visibleNew.Count > 0;

            if (activeModule == 1 && !rookieLoaded)
            {
                await RunCheckAsync();
            }
            else
            {
                string modName = activeModule == 1 ? "强力新晋法师" : "顶级施法材料";
                UpdateStatus(string.Format("已切换至「{0}」：共 {1} 部（未看 {2} 部）。", modName, allItems.Count, visibleNew.Count));
            }
        }

        static string NormalizeForDedupe(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            return Regex.Replace(s.ToLowerInvariant(), @"[\s\p{P}\p{S}【】「」『』《》·｜|]+", "");
        }

        static string CleanAndDedupeIntro(string rawIntro, string headerTitle, string code)
        {
            if (string.IsNullOrWhiteSpace(rawIntro)) return "";
            string text = rawIntro.Replace("\r\n", "\n").Replace("\r", "\n").Trim();

            // Remove redundant leading 【厂商：... ｜ 时长：... ｜ 版本：中文字幕】 line (already shown in metadata bar)
            text = Regex.Replace(text, @"^【[^】\n]*(?:厂商|时长|版本)[：:][^】\n]*】\s*\n?", "", RegexOptions.IgnoreCase).Trim();

            string normTitle = NormalizeForDedupe(headerTitle);
            string normCode = NormalizeForDedupe(code);
            var lines = text.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var kept = new List<string>();
            var seenNorms = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(normTitle)) seenNorms.Add(normTitle);

            foreach (var rawLine in lines)
            {
                string line = rawLine.Trim();
                if (string.IsNullOrEmpty(line)) continue;
                string normLine = NormalizeForDedupe(line);
                if (string.IsNullOrEmpty(normLine)) continue;

                // Strip leading repeated code/title inside the same line
                if (!string.IsNullOrEmpty(normCode) && normLine == normCode) continue;
                if (!string.IsNullOrEmpty(normTitle) && normTitle.Length >= 8)
                {
                    if (normLine == normTitle) continue;
                    // If line starts with the full title followed by more text, keep only the extra text
                    if (normLine.StartsWith(normTitle) && line.Length > headerTitle.Length + 6)
                    {
                        int idx = line.IndexOf(headerTitle, StringComparison.OrdinalIgnoreCase);
                        if (idx == 0)
                        {
                            line = line.Substring(headerTitle.Length).TrimStart(' ', '：', ':', '-', '—', '。', '！', '!', '，', ',').Trim();
                            normLine = NormalizeForDedupe(line);
                            if (string.IsNullOrEmpty(normLine)) continue;
                        }
                    }
                    else if (normTitle.Contains(normLine) && normLine.Length >= 10)
                    {
                        continue;
                    }
                }

                if (!seenNorms.Add(normLine)) continue;
                kept.Add(line);
            }

            return string.Join("\r\n", kept).Trim();
        }

        void UpdateDetailPanel()
        {
            var it = SelectedItem();
            UpdateDetailCover(it);
            if (it == null)
            {
                btnDetailPlay.Enabled = false;
                if (btnDetailCopyCode != null) btnDetailCopyCode.Enabled = false;
                lblDetailHeader.Text = "点击左侧列表任意影片查看详情";
                if (lblDetailMeta != null) lblDetailMeta.Text = "";
                txtDetailIntro.Text = "选中左侧任意影片后，这里会展示高清封面、中文简介与一键播放按钮。";
                return;
            }

            btnDetailPlay.Enabled = true;
            if (btnDetailCopyCode != null) btnDetailCopyCode.Enabled = true;
            string matchLabel = it.JableMatched
                ? (it.HasChineseSub ? "Jable中字" : "Jable可播")
                : (it.JableMatchState == "error" ? "待核验" : "未收录");

            if (lblDetailMeta != null)
            {
                var metaItems = new List<string>
                {
                    "[" + it.Code + "]",
                    "#" + it.ActressRank + " " + it.ActressName,
                    it.ReleaseDate,
                    matchLabel
                };
                if (!string.IsNullOrWhiteSpace(it.Studio)) metaItems.Add(it.Studio);
                if (!string.IsNullOrWhiteSpace(it.Duration)) metaItems.Add(it.Duration);
                lblDetailMeta.Text = string.Join(" · ", metaItems.Where(x => !string.IsNullOrWhiteSpace(x)));
            }

            if (showOriginalJp)
            {
                string jpTitle = !string.IsNullOrWhiteSpace(it.Title) ? it.Title : (it.DisplayTitle ?? "");
                lblDetailHeader.Text = jpTitle;
                string rawJp = !string.IsNullOrWhiteSpace(it.IntroJp) ? it.IntroJp : (it.JableSnippet ?? "");
                string cleanedJp = CleanAndDedupeIntro(rawJp, jpTitle, it.Code);
                txtDetailIntro.Text = !string.IsNullOrWhiteSpace(cleanedJp) ? cleanedJp : "暂无更多日文剧情简介。";
            }
            else
            {
                string zhTitle = !string.IsNullOrWhiteSpace(it.DisplayTitle) ? it.DisplayTitle : (it.Title ?? "");
                lblDetailHeader.Text = zhTitle;
                if (!string.IsNullOrWhiteSpace(it.IntroZh))
                {
                    string cleanedZh = CleanAndDedupeIntro(it.IntroZh, zhTitle, it.Code);
                    txtDetailIntro.Text = !string.IsNullOrWhiteSpace(cleanedZh) ? cleanedZh : "暂无更多中文剧情简介。";
                }
                else if (config.translateToZh && !string.IsNullOrWhiteSpace(it.Code))
                {
                    string fallback = CleanAndDedupeIntro(it.JableSnippet, zhTitle, it.Code);
                    txtDetailIntro.Text = string.IsNullOrWhiteSpace(fallback)
                        ? "正在加载并翻译该影片中文简介..."
                        : ("正在加载并翻译详细简介...\r\n\r\n" + fallback);
                    TriggerOnDemandSynopsis(it);
                }
                else
                {
                    string cleaned = CleanAndDedupeIntro(it.DisplayIntro, zhTitle, it.Code);
                    txtDetailIntro.Text = !string.IsNullOrWhiteSpace(cleaned) ? cleaned : "暂无更多剧情简介。";
                }
            }
        }

        void UpdateDetailCover(VideoItem it)
        {
            if (picDetailCover == null || lblCoverHint == null) return;
            if (it == null)
            {
                coverLoadSeq++;
                currentCoverKey = "";
                currentCoverBytes = null;
                SetDetailCoverBitmap(null, "封面预览");
                return;
            }

            string key = !string.IsNullOrWhiteSpace(it.Code) ? it.Code.Trim().ToUpperInvariant() : (it.CoverUrl ?? "");
            if (string.Equals(currentCoverKey, key, StringComparison.OrdinalIgnoreCase) && picDetailCover.Image != null)
            {
                return;
            }

            currentCoverKey = key;
            currentCoverBytes = null;
            int mySeq = ++coverLoadSeq;

            byte[] cached;
            if (CoverImageCache.TryGetCached(key, out cached))
            {
                var bmp = CoverImageCache.DecodeBitmap(cached);
                if (bmp != null)
                {
                    currentCoverBytes = cached;
                    SetDetailCoverBitmap(bmp, null);
                    return;
                }
            }

            var candidates = CoverImageCache.BuildCandidateUrls(it);
            if (candidates.Count == 0)
            {
                SetDetailCoverBitmap(null, "暂无封面");
                return;
            }

            SetDetailCoverBitmap(null, "封面加载中...");
            Task.Run(() =>
            {
                byte[] bytes = CoverImageCache.FetchForVideo(it, key);
                Bitmap bmp = bytes != null ? CoverImageCache.DecodeBitmap(bytes) : null;

                if (IsDisposed || !IsHandleCreated)
                {
                    if (bmp != null) bmp.Dispose();
                    return;
                }

                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (IsDisposed || mySeq != coverLoadSeq)
                        {
                            if (bmp != null) bmp.Dispose();
                            return;
                        }
                        if (bmp != null)
                        {
                            currentCoverBytes = bytes;
                            SetDetailCoverBitmap(bmp, null);
                        }
                        else
                        {
                            SetDetailCoverBitmap(null, "封面加载失败");
                        }
                    }));
                }
                catch
                {
                    if (bmp != null) bmp.Dispose();
                }
            });
        }

        void SetDetailCoverBitmap(Bitmap bmp, string hintText)
        {
            var old = picDetailCover.Image;
            picDetailCover.Image = bmp;
            if (old != null && !ReferenceEquals(old, bmp))
            {
                try { old.Dispose(); } catch { }
            }
            if (bmp != null)
            {
                lblCoverHint.Visible = false;
                picDetailCover.Cursor = Cursors.Hand;
            }
            else
            {
                lblCoverHint.Text = hintText ?? "";
                lblCoverHint.Visible = true;
                picDetailCover.Cursor = Cursors.Default;
            }
        }

        void ShowCoverLightbox()
        {
            if (currentCoverBytes == null || currentCoverBytes.Length == 0) return;
            var bmp = CoverImageCache.DecodeBitmap(currentCoverBytes);
            if (bmp == null) return;

            var it = SelectedItem();
            string title = it != null ? string.Format("[{0}] {1}", it.Code, it.DisplayTitle) : "影片封面大图";

            using (bmp)
            using (var dlg = new Form())
            {
                dlg.Text = title;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.BackColor = Color.FromArgb(15, 23, 42);
                dlg.KeyPreview = true;
                dlg.Size = UiScale.Sz(920, 660);
                dlg.MinimumSize = UiScale.Sz(480, 360);
                try { dlg.Icon = Icon; } catch { }

                var pb = new PictureBox
                {
                    Dock = DockStyle.Fill,
                    Image = bmp,
                    SizeMode = PictureBoxSizeMode.Zoom,
                    BackColor = Color.FromArgb(15, 23, 42),
                    Cursor = Cursors.Hand
                };
                pb.Click += (s, e) => dlg.Close();
                dlg.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) dlg.Close(); };
                dlg.Controls.Add(pb);
                dlg.ShowDialog(this);
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
            if (picDetailCover != null && picDetailCover.Image != null)
            {
                try { picDetailCover.Image.Dispose(); picDetailCover.Image = null; } catch { }
            }
            base.OnFormClosed(e);
        }

        void TriggerOnDemandSynopsis(VideoItem it)
        {
            if (it == null || string.IsNullOrWhiteSpace(it.Code)) return;
            lock (loadingIntroCodes)
            {
                if (!loadingIntroCodes.Add(it.Code)) return;
            }
            Task.Run(() =>
            {
                try
                {
                    VideoEnricher.EnrichAndTranslateSingle(it, false, null);
                    VideoCacheStore.Save();
                }
                finally
                {
                    lock (loadingIntroCodes) loadingIntroCodes.Remove(it.Code);
                }
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((Action)(() =>
                {
                    if (IsDisposed) return;
                    UpdateRowDisplay(it);
                    if (SelectedItem() == it) UpdateDetailPanel();
                }));
            });
        }

        void UpdateRowDisplay(VideoItem it)
        {
            if (it == null) return;
            if (SelectedItem() == it) UpdateDetailPanel();
        }

        void StartBackgroundSynopsisWarmup(List<VideoItem> targets)
        {
            if (targets == null || targets.Count == 0 || !config.translateToZh) return;
            int mySeq = ++bgEnrichSeq;
            var pending = targets.Where(x => string.IsNullOrWhiteSpace(x.IntroZh)).Take(30).ToList();
            if (pending.Count == 0) return;

            Task.Run(() =>
            {
                var sem = new SemaphoreSlim(3);
                var tasks = pending.Select(it => Task.Run(() =>
                {
                    if (bgEnrichSeq != mySeq || IsDisposed) return;
                    sem.Wait();
                    try
                    {
                        if (bgEnrichSeq != mySeq || IsDisposed) return;
                        VideoEnricher.EnrichAndTranslateSingle(it, false, null);
                        if (IsDisposed || !IsHandleCreated || bgEnrichSeq != mySeq) return;
                        BeginInvoke((Action)(() =>
                        {
                            if (IsDisposed || bgEnrichSeq != mySeq) return;
                            UpdateRowDisplay(it);
                            if (SelectedItem() == it) UpdateDetailPanel();
                        }));
                    }
                    finally
                    {
                        sem.Release();
                    }
                })).ToArray();
                Task.WaitAll(tasks);
                VideoCacheStore.Save();
            });
        }

        async Task VerifyPendingItemsAsync()
        {
            var pending = allItems.Where(x => x.JableMatchState == "pending").ToList();
            if (pending.Count == 0 || isRunning) return;
            isRunning = true;
            btnCheck.Enabled = false;
            progressBar.Minimum = 0;
            progressBar.Maximum = 100;
            progressBar.Value = 0;
            UpdateStatus(string.Format("正在补充核验 {0} 部已看历史影片的 Jable 收录状态...", pending.Count));
            try
            {
                var stats = await Task.Run(() => JableMatcher.VerifyAll(
                    pending,
                    config,
                    watchlist,
                    (done, total, label) =>
                    {
                        BeginInvoke((Action)(() =>
                        {
                            progressBar.Value = total > 0 ? Math.Min(90, (int)(done * 90.0 / total)) : 90;
                            lblStatus.Text = string.Format("补充核验历史影片 {0}/{1}（{2}）", done, total, label);
                        }));
                    },
                    null,
                    false,
                    () => { if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)(() => RefreshGrid())); }
                ));
                if (!string.IsNullOrWhiteSpace(stats.DiagnosticSummary)) lastProbeDiag = stats.DiagnosticSummary;
                var newlyMatched = pending.Where(x => x.JableMatched).ToList();
                if (newlyMatched.Count > 0 && config.translateToZh)
                {
                    await Task.Run(() => VideoEnricher.BatchTranslateTitles(newlyMatched, null));
                }
                progressBar.Value = 100;
                RefreshGrid();
                UpdateStatus(string.Format("历史影片补充核验完成（引擎：{0}）：命中 {1} 部，未收录 {2} 部。",
                    stats.ActiveEngine ?? "无", stats.MatchedCount, stats.NotFoundCount));
                StartBackgroundSynopsisWarmup(newlyMatched);
            }
            finally
            {
                isRunning = false;
                btnCheck.Enabled = true;
            }
        }

        async Task ReverifySelectedAsync()
        {
            if (isRunning) return;
            var it = SelectedItem();
            if (it == null) return;
            isRunning = true;
            btnCheck.Enabled = false;
            UpdateStatus("正在重新核验 Jable 索引并翻译 " + it.Code + " ...");
            try
            {
                await Task.Run(() =>
                {
                    JableMatcher.VerifySingle(it, config, watchlist, null);
                    if (config.translateToZh)
                    {
                        VideoEnricher.EnrichAndTranslateSingle(it, true, null);
                        VideoCacheStore.Save();
                    }
                });
                RefreshGrid();
                UpdateDetailPanel();
                UpdateStatus(string.Format("已完成 {0} 的重新核验与中文翻译：{1}",
                    it.Code, it.JableMatched ? ("已匹配 " + it.JableUrl) : "暂未在 Jable 公开索引中找到"));
            }
            catch (Exception ex)
            {
                UpdateStatus("重新核验出错：" + ex.Message);
            }
            finally
            {
                isRunning = false;
                btnCheck.Enabled = true;
            }
        }

        Button MakeButton(string text, Color bg, Color fg)
        {
            var b = new Button
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = UiScale.Sz(0, 38),
                Padding = UiScale.P(14, 6, 14, 6),
                FlatStyle = FlatStyle.Flat,
                BackColor = bg,
                ForeColor = fg,
                Cursor = Cursors.Hand,
                Margin = UiScale.P(0, 0, 10, 4)
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            b.FlatAppearance.BorderSize = bg == Color.FromArgb(241, 245, 249) ? 1 : 0;
            return b;
        }

        VideoItem SelectedItem()
        {
            if (grid.SelectedRows.Count == 0) return null;
            return grid.SelectedRows[0].Tag as VideoItem;
        }

        void OpenUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            bool isLocalKnownFile = string.Equals(url, Program.ReportPath, StringComparison.OrdinalIgnoreCase)
                || string.Equals(url, Program.WatchlistPath, StringComparison.OrdinalIgnoreCase);
            if (!isLocalKnownFile && !Program.IsSafeHttpUrl(url))
            {
                MessageBox.Show("出于安全限制，仅允许打开 http/https 链接。", "安全提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show("无法打开链接：" + ex.Message); }
        }

        void UpdateStatus(string text)
        {
            if (InvokeRequired) { BeginInvoke((Action)(() => UpdateStatus(text))); return; }
            lblStatus.Text = text;
            if (statusTip != null) statusTip.SetToolTip(lblStatus, text + "\n（点击状态栏可查看搜索引擎诊断详情）");
        }

        async Task RunCheckAsync()
        {
            if (isRunning) return;
            isRunning = true;
            bgEnrichSeq++;
            btnCheck.Enabled = false;
            btnMarkSeen.Enabled = false;
            watchlist = Program.LoadWatchlist();
            config = Program.LoadConfig();
            config.includeUpcoming = chkUpcoming.Checked;
            config.onlyJableMatched = chkOnlyJable.Checked;

            bool isRookieMode = activeModule == 1;
            string modLabel = isRookieMode ? "强力新晋法师" : "顶级施法材料";

            var swTotal = Stopwatch.StartNew();
            progressBar.Minimum = 0;
            progressBar.Maximum = 100;
            progressBar.Value = 0;
            UpdateStatus(isRookieMode
                ? "第 1/3 步：正在检索近半年潜力新人与重点新秀（FANZA 出道榜 + DMM 新人）..."
                : string.Format("第 1/3 步：正在高速并发检索 {0} 位女优近期作品（DMM + AV-Wiki）...", watchlist.top20.Count));

            var errs = new List<string>();
            try
            {
                // Stage 1: Fetch catalog concurrently (0 -> 45%)
                var fetched = await Task.Run(() => isRookieMode
                    ? Fetcher.FetchRookies(
                        watchlist,
                        config,
                        (done, total, name) =>
                        {
                            BeginInvoke((Action)(() =>
                            {
                                int pct = total > 0 ? (int)(done * 45.0 / total) : 45;
                                progressBar.Value = Math.Min(45, pct);
                                lblStatus.Text = string.Format("第 1/3 步：拉取强力新晋法师 {0}/{1}（{2}）", done, total, name);
                            }));
                        },
                        msg => { lock (errs) errs.Add(msg); }
                    )
                    : Fetcher.FetchAll(
                        watchlist,
                        config,
                        (done, total, name) =>
                        {
                            BeginInvoke((Action)(() =>
                            {
                                int pct = total > 0 ? (int)(done * 45.0 / total) : 45;
                                progressBar.Value = Math.Min(45, pct);
                                lblStatus.Text = string.Format("第 1/3 步：扫描作品 {0}/{1}（已完成 {2}）", done, total, name);
                            }));
                        },
                        msg => { lock (errs) errs.Add(msg); }
                    ));

                if (isRookieMode)
                {
                    rookieItems = fetched;
                    rookieLoaded = true;
                }
                else
                {
                    top20Items = fetched;
                }
                allItems = fetched;

                // Apply any locally cached Jable matches & translations instantaneously (0ms)
                JableMatcher.ApplyCachedDataToAll(allItems);

                // Stage 2: Verify ONLY unseen candidates when "仅显示未看新片" is checked (cuts work by ~75%!)
                var verifyScope = chkOnlyNew.Checked ? allItems.Where(x => x.IsNew).ToList() : allItems;
                var verifyStats = new JableVerifyStats();
                if (verifyScope.Count > 0)
                {
                    UpdateStatus(string.Format("第 2/3 步：[{0}] 正在核验 {1} 部候选影片的 Jable 收录状态...", modLabel, verifyScope.Count));
                    verifyStats = await Task.Run(() => JableMatcher.VerifyAll(
                        verifyScope,
                        config,
                        watchlist,
                        (done, total, label) =>
                        {
                            BeginInvoke((Action)(() =>
                            {
                                int pct = 45 + (total > 0 ? (int)(done * 40.0 / total) : 40);
                                progressBar.Value = Math.Min(85, pct);
                                lblStatus.Text = string.Format("第 2/3 步：核验 Jable 收录 {0}/{1}（{2}）", done, total, label);
                            }));
                        },
                        msg => { lock (errs) errs.Add(msg); },
                        false,
                        () => { if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)(() => RefreshGrid())); }
                    ));
                    if (!string.IsNullOrWhiteSpace(verifyStats.DiagnosticSummary))
                        lastProbeDiag = verifyStats.DiagnosticSummary;
                }

                // Stage 3A: Fast batch title translation (~1s) so list is immediately readable in Chinese
                var displayTargets = chkOnlyJable.Checked
                    ? verifyScope.Where(x => x.JableMatched).ToList()
                    : verifyScope;
                if (displayTargets.Count > 0 && config.translateToZh)
                {
                    progressBar.Value = 90;
                    UpdateStatus(string.Format("第 3/3 步：[{0}] 正在批量翻译 {1} 部影片中文标题...", modLabel, displayTargets.Count));
                    await Task.Run(() => VideoEnricher.BatchTranslateTitles(displayTargets, msg => { lock (errs) errs.Add(msg); }));
                }

                swTotal.Stop();
                progressBar.Value = 100;
                RefreshGrid();

                var visibleNew = allItems.Where(x => x.IsNew && (!chkOnlyJable.Checked || x.JableMatched)).ToList();
                btnMarkSeen.Enabled = visibleNew.Count > 0;

                var reportSource = chkOnlyJable.Checked ? allItems.Where(x => x.JableMatched).ToList() : allItems;
                if (reportSource.Count > 0)
                {
                    var reportItems = visibleNew.Count > 0 ? visibleNew : reportSource;
                    ReportGenerator.GenerateHtml(reportItems, allItems.Count, Program.ReportPath);
                }

                string msgDone = string.Format("[{0}] 完成（{1:0.0}秒，引擎：{2}）：扫描 {3} 部，核验新片 {4} 部 → Jable 已收录 {5} 部，过滤未收录 {6} 部",
                    modLabel, swTotal.Elapsed.TotalSeconds, verifyStats.ActiveEngine ?? "无", allItems.Count, verifyScope.Count, verifyStats.MatchedCount, verifyStats.NotFoundCount);
                if (allItems.Count == 0 && errs.Count > 0)
                    msgDone = "未能抓到任何作品（请确认本机已开启可访问 DMM 的系统代理）";
                else if (verifyStats.ProbeFailedAll && verifyStats.BingRedirectedToCn)
                    msgDone = string.Format("抓到 {0} 部（{1:0.0}秒），检测到 Bing 被代理直连至国内版 cn.bing.com（屏蔽 jable.tv）— 点此处或「索引引擎/诊断」解决",
                        allItems.Count, swTotal.Elapsed.TotalSeconds);
                else if (verifyStats.ProbeFailedAll)
                    msgDone = string.Format("抓到 {0} 部（{1:0.0}秒），公开搜索引擎均未返回 jable.tv 索引 — 点此处或「索引引擎/诊断」查看详情与配置 API",
                        allItems.Count, swTotal.Elapsed.TotalSeconds);
                UpdateStatus(msgDone);

                // Stage 3B: Quietly warm up full DMM Chinese introductions in background without blocking user
                StartBackgroundSynopsisWarmup(displayTargets);
            }
            catch (Exception ex)
            {
                UpdateStatus("检查出错：" + ex.Message);
                MessageBox.Show("检查过程发生错误：\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                isRunning = false;
                btnCheck.Enabled = true;
            }
        }

        async Task OpenSearchEngineDialogAsync()
        {
            bool triggerRescan = false;
            using (var dlg = new Form())
            {
                dlg.AutoScaleMode = AutoScaleMode.None;
                dlg.Text = "Jable 公开索引引擎设置与诊断";
                dlg.Size = UiScale.Sz(680, 470);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.Font = new Font("Microsoft YaHei UI", 9.5f);
                dlg.BackColor = Color.White;
                dlg.Padding = UiScale.P(16, 14, 16, 14);

                var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 6 };
                tbl.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                var lblProv = new Label { Text = "首选索引源：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 8, 10, 8) };
                var cbo = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Margin = UiScale.P(0, 4, 0, 8) };
                cbo.Items.AddRange(new object[]
                {
                    "自动免费索引 (Bing国际版 / DuckDuckGo Lite)",
                    "Serper.dev Google 搜索 API（推荐，免费 2500 次，最准最快）",
                    "Brave Search API（每月免费 2000 次，支持 safesearch=off）"
                });
                cbo.SelectedIndex = string.Equals(config.searchApiProvider, "serper", StringComparison.OrdinalIgnoreCase) ? 1
                    : string.Equals(config.searchApiProvider, "brave", StringComparison.OrdinalIgnoreCase) ? 2 : 0;

                var lblKey = new Label { Text = "API Key（选填）：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 8, 10, 8) };
                var txtKey = new TextBox { Dock = DockStyle.Fill, Text = config.searchApiKey ?? "", Margin = UiScale.P(0, 4, 0, 8) };

                var lblHelp = new Label
                {
                    AutoSize = true,
                    ForeColor = Color.FromArgb(71, 85, 105),
                    Margin = UiScale.P(0, 4, 0, 10),
                    Text = "为什么免费引擎有时返回 0 条？\n" +
                           "1) 代理规则模式常把 bing.com 直连到国内版 cn.bing.com（屏蔽 jable.tv）→ 把 bing.com 改为走代理或切全局即可；\n" +
                           "2) 更省心的方案：去 serper.dev 或 api.search.brave.com 免费领一个 API Key 填在上方，1~2 秒精准匹配且永不误判。"
                };

                var lblDiagTitle = new Label
                {
                    Text = "最近一次引擎探测诊断日志（已保存至 last_probe.log）：",
                    AutoSize = true,
                    Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
                    ForeColor = Color.FromArgb(15, 23, 42),
                    Margin = UiScale.P(0, 4, 0, 4)
                };

                string diagContent = !string.IsNullOrWhiteSpace(lastProbeDiag)
                    ? lastProbeDiag
                    : (File.Exists(Program.ProbeLogPath) ? File.ReadAllText(Program.ProbeLogPath, Encoding.UTF8) : "尚未执行探测，点击「保存并立即核验」后将显示各引擎详细状态。");
                var txtDiag = new TextBox
                {
                    Dock = DockStyle.Fill,
                    Multiline = true,
                    ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical,
                    BackColor = Color.FromArgb(248, 250, 252),
                    Font = new Font("Consolas", 9.5f),
                    Text = diagContent.Replace("\r\n", "\n").Replace("\n", "\r\n"),
                    Margin = UiScale.P(0, 0, 0, 10)
                };

                var btnRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false };
                var btnSaveScan = MakeButton("保存并立即重新核验", Color.FromArgb(37, 99, 235), Color.White);
                btnSaveScan.Click += (s, e) =>
                {
                    config.searchApiProvider = cbo.SelectedIndex == 1 ? "serper" : cbo.SelectedIndex == 2 ? "brave" : "auto";
                    config.searchApiKey = (txtKey.Text ?? "").Trim();
                    Program.SaveConfig(config);
                    triggerRescan = true;
                    dlg.Close();
                };
                var btnClose = MakeButton("关闭", Color.FromArgb(241, 245, 249), Color.FromArgb(51, 65, 85));
                btnClose.Click += (s, e) => dlg.Close();
                btnRow.Controls.Add(btnSaveScan);
                btnRow.Controls.Add(btnClose);

                tbl.Controls.Add(lblProv, 0, 0);
                tbl.Controls.Add(cbo, 1, 0);
                tbl.Controls.Add(lblKey, 0, 1);
                tbl.Controls.Add(txtKey, 1, 1);
                tbl.Controls.Add(lblHelp, 0, 2);
                tbl.SetColumnSpan(lblHelp, 2);
                tbl.Controls.Add(lblDiagTitle, 0, 3);
                tbl.SetColumnSpan(lblDiagTitle, 2);
                tbl.Controls.Add(txtDiag, 0, 4);
                tbl.SetColumnSpan(txtDiag, 2);
                tbl.Controls.Add(btnRow, 0, 5);
                tbl.SetColumnSpan(btnRow, 2);

                dlg.Controls.Add(tbl);
                dlg.ShowDialog(this);
            }

            if (triggerRescan && !isRunning)
            {
                await RunCheckAsync();
            }
        }

        void RefreshGrid()
        {
            grid.Rows.Clear();
            string kw = (txtFilter.Text ?? "").Trim();
            var filtered = allItems.Where(it =>
            {
                if (chkOnlyNew.Checked && !it.IsNew) return false;
                if (chkOnlyJable.Checked && !it.JableMatched) return false;
                if (kw.Length > 0)
                {
                    return (it.ActressName ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                        || (it.Code ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                        || (it.DisplayTitle ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                        || (it.DisplayIntro ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                        || (it.Title ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0;
                }
                return true;
            }).ToList();

            foreach (var it in filtered)
            {
                string tag;
                if (it.JableMatched)
                    tag = (it.IsNew ? "★" : "") + (it.HasChineseSub ? "中字" : "可播");
                else
                    tag = (it.IsNew ? "新" : "旧") + (it.JableMatchState == "error" ? "待核" : "无");

                string shortDate = it.ReleaseDate ?? "";
                if (shortDate.Length == 10 && shortDate[4] == '/' && shortDate[7] == '/')
                    shortDate = shortDate.Substring(2); // 2026/12/22 -> 26/12/22

                int idx = grid.Rows.Add(tag, it.ActressName, it.Code, shortDate);
                var row = grid.Rows[idx];
                row.Height = UiScale.S(32);
                row.Tag = it;
                if (it.IsNew && it.JableMatched)
                {
                    row.Cells["NewTag"].Style.ForeColor = it.HasChineseSub ? AppTheme.BadgeSubFg : AppTheme.BadgeNewFg;
                    row.Cells["NewTag"].Style.Font = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold);
                    row.Cells["Code"].Style.ForeColor = AppTheme.CodeAccentFg;
                    row.Cells["Code"].Style.Font = new Font("Consolas", 9.2f, FontStyle.Bold);
                }
                else
                {
                    row.DefaultCellStyle.ForeColor = AppTheme.TextMuted;
                }
            }

            if (grid.Rows.Count > 0)
                grid.Rows[0].Selected = true;
            UpdateDetailPanel();
        }

        void MarkAllNewAsSeen()
        {
            var newItems = allItems.Where(x => x.IsNew && (!chkOnlyJable.Checked || x.JableMatched)).ToList();
            if (newItems.Count == 0) return;
            foreach (var it in newItems)
            {
                if (!watchlist.seenVideoCodes.Contains(it.Code, StringComparer.OrdinalIgnoreCase))
                    watchlist.seenVideoCodes.Add(it.Code);
                it.IsNew = false;
            }
            Program.SaveWatchlist(watchlist);
            RefreshGrid();
            btnMarkSeen.Enabled = false;
            UpdateStatus(string.Format("已将 {0} 部 Jable 新片全部写入 watchlist.json 去重列表。", newItems.Count));
        }

        void OpenHtmlReport()
        {
            var baseList = chkOnlyJable.Checked ? allItems.Where(x => x.JableMatched).ToList() : allItems;
            var list = chkOnlyNew.Checked ? baseList.Where(x => x.IsNew).ToList() : baseList;
            if (list.Count == 0) list = baseList;
            if (list.Count > 0) ReportGenerator.GenerateHtml(list, allItems.Count, Program.ReportPath);
            if (File.Exists(Program.ReportPath))
                OpenUrl(Program.ReportPath);
            else
                MessageBox.Show("请先点击「立即检查新片」后再打开报告。", "提示");
        }

        void OpenPushDialog()
        {
            using (var dlg = new Form())
            {
                dlg.AutoScaleMode = AutoScaleMode.None;
                dlg.Text = "微信推送配置（便携保存在 push_config.json）";
                dlg.Size = UiScale.Sz(580, 320);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.Font = new Font("Microsoft YaHei UI", 10f);
                dlg.BackColor = Color.White;
                dlg.Padding = UiScale.P(18, 16, 18, 16);

                var tbl = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    ColumnCount = 2,
                    RowCount = 4
                };
                tbl.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                var lblCh = new Label { Text = "推送通道：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 8, 10, 10) };
                var cbo = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Margin = UiScale.P(0, 4, 0, 10) };
                cbo.Items.AddRange(new object[] { "不启用 (none)", "PushPlus 推送加 (pushplus)", "Server酱 (serverchan)", "企业微信机器人 Webhook (wecom)" });
                cbo.SelectedIndex = config.channel == "pushplus" ? 1 : config.channel == "serverchan" ? 2 : config.channel == "wecom" ? 3 : 0;

                var lblKey = new Label { Text = "Token / URL：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 8, 10, 10) };
                var txtKey = new TextBox { Dock = DockStyle.Fill, Text = config.tokenOrUrl ?? "", Margin = UiScale.P(0, 4, 0, 10) };

                var lblHelp = new Label
                {
                    Dock = DockStyle.Fill,
                    ForeColor = Color.FromArgb(100, 116, 139),
                    Margin = UiScale.P(0, 6, 0, 10),
                    Text = "PushPlus：填官网扫码获取的 token；Server酱：填 SendKey；\n企业微信：填群机器人完整 Webhook 链接。\n配置随目录携带，换电脑免重配。"
                };

                var btnRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false };
                var btnSendNow = MakeButton("立即推送当前新片", Color.FromArgb(16, 185, 129), Color.White);
                btnSendNow.Click += (s, e) =>
                {
                    config.channel = cbo.SelectedIndex == 1 ? "pushplus" : cbo.SelectedIndex == 2 ? "serverchan" : cbo.SelectedIndex == 3 ? "wecom" : "none";
                    config.tokenOrUrl = txtKey.Text.Trim();
                    Program.SaveConfig(config);
                    var pool = chkOnlyJable.Checked ? allItems.Where(x => x.JableMatched).ToList() : allItems;
                    var toSend = pool.Where(x => x.IsNew).ToList();
                    if (toSend.Count == 0) toSend = pool.Take(5).ToList();
                    if (toSend.Count == 0) { MessageBox.Show("当前没有符合条件（Jable 已收录）的影片可推送。", "提示"); return; }
                    try
                    {
                        string res = Pusher.Push(config, toSend);
                        MessageBox.Show("推送请求已发送，返回结果：\n" + res, "推送完成");
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("推送失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                };

                var btnSave = MakeButton("保存配置", Color.FromArgb(37, 99, 235), Color.White);
                btnSave.Click += (s, e) =>
                {
                    config.channel = cbo.SelectedIndex == 1 ? "pushplus" : cbo.SelectedIndex == 2 ? "serverchan" : cbo.SelectedIndex == 3 ? "wecom" : "none";
                    config.tokenOrUrl = txtKey.Text.Trim();
                    Program.SaveConfig(config);
                    MessageBox.Show("配置已保存！", "成功");
                };

                btnRow.Controls.Add(btnSendNow);
                btnRow.Controls.Add(btnSave);

                tbl.Controls.Add(lblCh, 0, 0);
                tbl.Controls.Add(cbo, 1, 0);
                tbl.Controls.Add(lblKey, 0, 1);
                tbl.Controls.Add(txtKey, 1, 1);
                tbl.Controls.Add(lblHelp, 0, 2);
                tbl.SetColumnSpan(lblHelp, 2);
                tbl.Controls.Add(btnRow, 0, 3);
                tbl.SetColumnSpan(btnRow, 2);

                dlg.Controls.Add(tbl);
                dlg.ShowDialog(this);
            }
        }

        async Task OpenManageActressesDialogAsync()
        {
            if (isRunning)
            {
                MessageBox.Show("正在扫描中，请等待本次扫描完成后再修改名单。", "提示");
                return;
            }

            watchlist = Program.LoadWatchlist();
            using (var dlg = new ManageActressesForm(watchlist))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    watchlist.top20 = dlg.ResultList;
                    Program.SaveWatchlist(watchlist);
                    UpdateStatus(string.Format("名单已更新：当前追踪 {0} 位女优（历史已去重 {1} 个番号）。", watchlist.top20.Count, watchlist.seenVideoCodes.Count));
                    var ask = MessageBox.Show(
                        string.Format("已保存自定义名单（共 {0} 位女优）。是否立即按新名单重新检查新片？", watchlist.top20.Count),
                        "名单保存成功",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question
                    );
                    if (ask == DialogResult.Yes)
                    {
                        await RunCheckAsync();
                    }
                }
            }
        }

        void ToggleWindowsSchedule()
        {
            const string taskName = "JableTop20DailyCheck";
            string exePath = Application.ExecutablePath;
            var res = MessageBox.Show(
                "是否在当前电脑设置「每天 20:00 自动静默检查」？\n\n" +
                "• 点击「是」：创建 Windows 计划任务（有新片才弹右下角通知/推微信，无新片不打扰）\n" +
                "• 点击「否」：取消/删除本机定时任务\n" +
                "• 点击「取消」：不做改动",
                "本机定时任务设置",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question
            );
            if (res == DialogResult.Cancel) return;

            try
            {
                string args = res == DialogResult.Yes
                    ? string.Format("/Create /F /SC DAILY /ST 20:00 /TN \"{0}\" /TR \"\\\"{1}\\\" --silent\"", taskName, exePath)
                    : string.Format("/Delete /F /TN \"{0}\"", taskName);
                var psi = new ProcessStartInfo("schtasks.exe", args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    string outTxt = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                    p.WaitForExit();
                    if (p.ExitCode == 0)
                        MessageBox.Show(res == DialogResult.Yes ? "已在本机成功设置每天 20:00 自动静默检查！" : "已取消本机定时任务。", "完成");
                    else
                        MessageBox.Show("操作返回异常：\n" + outTxt, "提示");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法调用 schtasks：" + ex.Message, "错误");
            }
        }
    }

    class ActressSuggestion
    {
        public string CnName { get; set; }
        public string JpName { get; set; }
        public string Note { get; set; }
        public bool IsOnline { get; set; }
        public override string ToString()
        {
            string extra = string.IsNullOrEmpty(Note) ? "" : (" [" + Note + "]");
            string tag = IsOnline ? " (联网)" : "";
            return string.Format("{0}   →   日文：{1}{2}{3}", CnName, JpName, extra, tag);
        }
    }

    static class ActressSuggester
    {
        static readonly string[][] LocalDb = new string[][]
        {
            new[] { "竹内有纪", "竹内有紀", "竹內有紀|znyj|takeuchi yuki" },
            new[] { "濑户环奈", "瀬戸環奈", "瀨戶環奈|shhn|seto kanna" },
            new[] { "枫可怜", "楓カレン", "楓可憐|田中柠檬|田中レモン|fkl|kaede karen" },
            new[] { "彩月七绪", "彩月七緒", "cyqx|satsuki nao" },
            new[] { "小泽菜穗", "小沢菜穂", "小澤菜穗|小澤菜穂|xzch|ozawa naho" },
            new[] { "三叶千春", "三葉ちはる", "三葉千春|syqc|mitsuha chiharu" },
            new[] { "翼舞", "つばさ舞", "翼蓝|yw|tsubasa mai" },
            new[] { "八木奈奈", "八木奈々", "bmnn|yagi nana" },
            new[] { "美园和花", "美園和花", "myhh|misono waka" },
            new[] { "五日市芽依", "五日市芽依", "wrcyy|itsukaichi mei" },
            new[] { "三澄宁宁", "三澄寧々", "三澄寧寧|scnn|misumi nene" },
            new[] { "葵百合香", "葵百合香", "kbhx|aoi yurika" },
            new[] { "三好佑香", "三好佑香", "shyx|miyoshi yuka" },
            new[] { "凤美优", "鳳みゆ", "鳳美優|fmy|otori miyu" },
            new[] { "新有菜", "新ありな", "桥本有菜|橋本有菜|橋本ありな|xyc|qbyc|arata arina|hashimoto arina" },
            new[] { "桥本有菜", "橋本ありな", "橋本有菜|新有菜|新ありな|qbyc|hashimoto arina" },
            new[] { "青空光", "青空ひかり", "qkg|aozora hikari" },
            new[] { "白峰美羽", "白峰ミウ", "bfmy|shiromine miu" },
            new[] { "七濑爱丽丝", "七瀬アリス", "七瀨愛麗絲|qlals|nanase alice" },
            new[] { "橘玛丽", "橘メアリー", "橘瑪麗|jml|tachibana mary" },
            new[] { "美乃雀", "美乃すずめ", "mnq|mino suzume" },
            new[] { "凪光", "凪ひかる", "有栖花绯|有栖花緋|有栖花あか|汐世|zg|nagi hikaru|shiose" },
            new[] { "樱空桃", "桜空もも", "櫻空桃|ykt|sakura momo" },
            new[] { "河北彩伽", "河北彩伽", "河北彩花|hbcj|hbch|kawakita saika" },
            new[] { "河北彩花", "河北彩花", "河北彩伽|hbch|kawakita saika" },
            new[] { "三上悠亚", "三上悠亜", "三上悠亞|msyy|mikami yua" },
            new[] { "石川澪", "石川澪", "scl|ishikawa mio" },
            new[] { "桃乃木香奈", "桃乃木かな", "tnmxn|momonogi kana" },
            new[] { "伊藤舞雪", "伊藤舞雪", "ytwx|ito mayuki" },
            new[] { "明里䌷", "明里つむぎ", "明里紬|mlc|akari tsumugi" },
            new[] { "相泽南", "相沢みなみ", "相澤南|xzn|aizawa minami" },
            new[] { "深田咏美", "深田えいみ", "深田詠美|stym|fukada eimi" },
            new[] { "枫富爱", "楓ふうあ", "楓富愛|ffa|kaede fua" },
            new[] { "山手梨爱", "山手梨愛", "ssla|yamate ria" },
            new[] { "小宵虎南", "小宵こなん", "xyhn|koyoi konan" },
            new[] { "七森莉莉", "七ツ森りり", "qsll|nanatsumori riri" },
            new[] { "凉森玲梦", "涼森れむ", "涼森玲夢|lslm|suzumori remu" },
            new[] { "八挂海", "八掛うみ", "八掛海|bgh|yatsugake umi" },
            new[] { "野野浦暖", "野々浦暖", "yypn|nonoura non" },
            new[] { "铃村爱里", "鈴村あいり", "鈴村愛里|lcal|suzumura airi" },
            new[] { "葵司", "葵つかさ", "ks|aoi tsukasa" },
            new[] { "梦乃爱华", "夢乃あいか", "夢乃愛華|mnah|yumeno aika" },
            new[] { "鹫尾芽衣", "鷲尾めい", "鷲尾芽衣|笕纯|筧ジュン|jwyy|washio mei" },
            new[] { "奥田咲", "奥田咲", "奧田咲|adx|okuda saki" },
            new[] { "小岛南", "小島みなみ", "小島南|xdn|kojima minami" },
            new[] { "架乃由罗", "架乃ゆら", "架乃由羅|jnyl|kano yura" },
            new[] { "七泽美亚", "七沢みあ", "七澤美亞|qzmy|nanasawa mia" },
            new[] { "未步奈奈", "未歩なな", "wbnn|miho nana" },
            new[] { "宫下玲奈", "宮下玲奈", "gxln|miyashita rena" },
            new[] { "石原希望", "石原希望", "syxw|ishihara nozomi" },
            new[] { "葵伊吹", "葵いぶき", "kyc|aoi ibuki" },
            new[] { "小野六花", "小野六花", "xylh|ono rikka" },
            new[] { "松本一香", "松本いちか", "sbyx|matsumoto ichika" },
            new[] { "白桃华", "白桃はな", "白桃華|白桃花|bth|shirato hana" },
            new[] { "仓本堇", "倉本すみれ", "倉本菫|cbj|kuramoto sumire" },
            new[] { "沙月芽衣", "沙月芽衣", "syyy|satsuki mei" },
            new[] { "木下日葵", "木下ひまり", "mxrk|kinoshita himari" },
            new[] { "森日向子", "森日向子", "srxz|mori hinako" },
            new[] { "弥生美月", "弥生みづき", "彌生美月|ysmy|yayoi mizuki" },
            new[] { "乙爱丽丝", "乙アリス", "乙愛麗絲|yals|otsu alice" },
            new[] { "田中宁宁", "田中ねね", "田中寧寧|tznn|tanaka nene" },
            new[] { "吉根柚莉爱", "吉根ゆりあ", "吉根柚莉愛|jgyla|yoshine yuria" },
            new[] { "水卜樱", "水卜さくら", "水卜櫻|sby|miura sakura" },
            new[] { "安斋拉拉", "安齋らら", "安齋拉拉|宇都宫紫苑|宇都宮しをん|RION|azll|anzai rara" },
            new[] { "神木丽", "神木麗", "sml|kamiki rei" },
            new[] { "恋渕桃奈", "恋渕ももな", "戀渕桃奈|lytn|koibuchi momona" },
            new[] { "本庄铃", "本庄鈴", "bzl|honjo suzu" },
            new[] { "小仓由菜", "小倉由菜", "xcyc|ogura yuna" },
            new[] { "夏目响", "夏目響", "xmx|natsume hibiki" },
            new[] { "唯井真寻", "唯井まひろ", "唯井真尋|wjzx|tadai mahiro" },
            new[] { "纱仓真菜", "紗倉まな", "sczc|sakura mana" },
            new[] { "天海翼", "天海つばさ", "thy|amami tsubasa" },
            new[] { "希岛爱理", "希島あいり", "希島愛理|xdal|kijima airi" },
            new[] { "山岸绮花", "山岸あや花", "山岸逢花|山岸綺花|sgqh|sgfh|yamagishi ayaka" },
            new[] { "山岸逢花", "山岸逢花", "山岸绮花|山岸あや花|sgfh|yamagishi aika" },
            new[] { "天使萌", "天使もえ", "tsm|amatsuka moe" },
            new[] { "羽咲美晴", "羽咲みはる", "yxmq|usa miharu" },
            new[] { "神宫寺奈绪", "神宮寺ナオ", "神宮寺奈緒|sgsnx|jinguji nao" },
            new[] { "波多野结衣", "波多野結衣", "bdyjy|hatano yui" },
            new[] { "大槻响", "大槻ひびき", "大槻響|dgx|otsuki hibiki" },
            new[] { "森泽佳奈", "森沢かな", "森澤佳奈|szjn|morisawa kana" },
            new[] { "美谷朱音", "美谷朱音", "美谷朱里|mgzy|mgzl|mitani akane" },
            new[] { "篠田优", "篠田ゆう", "篠田優|xty|shinoda yu" },
            new[] { "北野未奈", "北野未奈", "bywn|kitano mina" },
            new[] { "藤森里穗", "藤森里穂", "fsls|fujimori riho" },
            new[] { "本乡爱", "本郷愛", "本鄉愛|二阶堂梦|二階堂夢|bxa|ejtm|hongo ai" },
            new[] { "坂道美琉", "miru", "坂道みる|miru|bdml" },
            new[] { "河合明日菜", "河合あすな", "hhmrc|kawai asuna" },
            new[] { "星宫一花", "星宮一花", "xgyh|hoshimiya ichika" },
            new[] { "高桥圣子", "高橋しょう子", "高橋聖子|gqsz|takahashi shoko" },
            new[] { "田野忧", "田野憂", "tyy|tano yu" },
            new[] { "金松季步", "金松季歩", "jsjb|kanematsu kiho" },
            new[] { "村上悠华", "村上悠華", "csyh|murakami yuka" },
            new[] { "塔乃花铃", "塔乃花鈴", "tnhl|tono karin" },
            new[] { "三田真铃", "三田真鈴", "stzl|mita marin" },
            new[] { "逢泽美优", "逢沢みゆ", "逢澤美優|fzmy|aizawa miyu" },
            new[] { "榊原萌", "榊原萌", "sym|sakakibara moe" },
            new[] { "小日向美优", "小日向みゆう", "小日向美優|清原美优|清原みゆう|xrxmy|kohinata miyu" },
            new[] { "浅野心", "浅野こころ", "淺野心|qyx|asano kokoro" },
            new[] { "儿玉七海", "兒玉七海", "eyqh|kodama nanami" },
            new[] { "五条恋", "五条恋", "五條戀|wtl|gojo ren" },
            new[] { "百田光希", "百田光稀", "btgx|momota mitsuki" },
            new[] { "仓木华", "倉木華", "cmh|kuraki hana" },
            new[] { "白上咲花", "白上咲花", "bsxh|shirakami emika" },
            new[] { "早坂雏", "早坂ひめ", "早坂雛|zbc|hayasaka hime" },
            new[] { "善场麻美", "善場まみ", "善場麻美|scmm|zenba mami" },
            new[] { "黑岛玲衣", "黒島玲衣", "黑島玲衣|hdly|kuroshima rei" },
            new[] { "新名爱明", "新名あみん", "新名愛明|xmam|niina amin" },
            new[] { "长浜蜜璃", "長浜みつり", "長濱蜜璃|cbml|nagahama mitsuri" },
            new[] { "小凑四叶", "小湊よつ葉", "小湊四葉|xcsy|kominato yotsuha" },
            new[] { "星乃莉子", "星乃莉子", "xnlz|hoshino riko" },
            new[] { "矢埜爱茉", "矢埜愛茉", "syam|yano ema" },
            new[] { "北冈果林", "北岡果林", "bggl|kitaoka karin" },
            new[] { "川越仁子", "川越にこ", "川越妮可|cyrz|kawagoe niko" },
            new[] { "樱乃莉乃", "桜乃りの", "櫻乃莉乃|ynln|sakurano rino" },
            new[] { "松井日奈子", "松井日奈子", "sjrn|matsui hinako" },
            new[] { "胡桃樱", "胡桃さくら", "胡桃櫻|hty|kurumi sakura" },
            new[] { "末广纯", "末広純", "末廣純|mgc|suehiro jun" },
            new[] { "前田美波", "前田美波", "qtmb|maeda minami" },
            new[] { "都月琉衣纱", "都月るいさ", "都月琉衣紗|dylys|miyatsuki ruisa" },
            new[] { "小坂七香", "小坂七香", "xbqx|kosaka nanaka" },
            new[] { "仁藤纱耶香", "仁藤さや香", "仁藤紗耶香|rtsyx|nito sayaka" },
            new[] { "广濑百合", "広瀬ゆり", "廣瀨百合|glbh|hirose yuri" },
            new[] { "月云夜", "月雲よる", "yyy|tsukikumo yoru" },
            new[] { "小野坂唯香", "小野坂ゆいか", "xybwx|onosaka yuika" },
            new[] { "九野雏乃", "九野ひなの", "九野雛乃|jycn|kuno hinano" },
            new[] { "逢月日葵", "逢月ひまり", "fyrk|aizuki himari" },
            new[] { "白石桃", "白石もも", "bst|shiraishi momo" },
            new[] { "十束琉羽", "十束るう", "ssly|totsuka ruu" },
            new[] { "真白风羽", "真白ふわり", "真白風羽|zbfy|mashiro fuwari" },
            new[] { "早濑堇", "早瀬すみれ", "早瀨菫|zlj|hayase sumire" },
            new[] { "海老咲蓝", "海老咲あお", "海老咲藍|hlxl|ebisaki ao" },
            new[] { "福田由爱", "福田ゆあ", "福田由愛|ftya|fukuda yua" },
            new[] { "一宫琉衣", "一宮るい", "ygly|ichimiya rui" },
            new[] { "紫堂留衣", "紫堂るい", "zdly|shido rui" },
            new[] { "纯白彩永", "純白彩永", "cbcy|mashiro sae" },
            new[] { "桃木结爱", "桃木結愛", "tmja|momoki yua" },
            new[] { "役野满里奈", "役野満里奈", "yymln|yakuno marina" },
            new[] { "美晴野乃", "美晴のん", "mqyn|miharu non" },
            new[] { "南泽海香", "南沢海香", "南澤海香|nzhx|minamisawa umika" },
            new[] { "中森心心奈", "中森ななみ", "zsxxn|nakamori nanami" },
            new[] { "水乃渚月", "水乃なのは", "snzy|mizuno nanoha" },
            new[] { "释爱丽丝", "釋アリス", "釋愛麗絲|sals|shaku alice" },
            new[] { "流川夕", "流川夕", "lcx|rukawa yu" },
            new[] { "蜜美杏", "蜜美杏", "mmx|mitsumi an" },
            new[] { "绘丽奈", "絵麗奈", "繪麗奈|素海霖|eln|erena" },
            new[] { "水户香奈", "水戸かな", "水戶香奈|shxn|mito kana" },
            new[] { "一乃葵", "一乃あおい", "ynk|ichino aoi" },
            new[] { "白石茉莉奈", "白石茉莉奈", "bsmln|shiraishi marina" },
            new[] { "风间由美", "風間ゆみ", "fjym|kazama yumi" },
            new[] { "友田真希", "友田真希", "ytzx|tomoda maki" },
            new[] { "爱弓凉", "愛弓りょう", "愛弓涼|agl|ayumi ryo" },
            new[] { "木下凛凛子", "木下凛々子", "木下凜凜子|mxllz|kinoshita ririko" },
            new[] { "多田有花", "多田有花", "dtyh|tada yuka" },
            new[] { "武藤彩香", "武藤あやか", "wtcx|muto ayaka" },
            new[] { "松下纱荣子", "松下紗栄子", "松下紗榮子|sxsrz|matsushita saeko" },
            new[] { "黑川堇", "黒川すみれ", "黑川菫|hcj|kurokawa sumire" },
            new[] { "大岛优香", "大島優香", "ddyx|oshima yuka" },
            new[] { "藤环奈", "藤かんな", "藤環奈|fhn|fuji kanna" },
            new[] { "叶山小百合", "葉山さゆり", "ysxbh|hayama sayuri" },
            new[] { "北条麻妃", "北条麻妃", "北條麻妃|btmf|hojo maki" },
            new[] { "小早川怜子", "小早川怜子", "xzclz|kobayakawa reiko" },
            new[] { "佐佐木明希", "佐々木あき", "zzmmx|sasaki aki" },
            new[] { "川上优", "川上ゆう", "川上優|csy|kawakami yu" },
            new[] { "翔田千里", "翔田千里", "xtql|shoda chisato" },
            new[] { "JULIA", "JULIA", "京香JULIA|julia|朱莉娅" },
            new[] { "凛音桃花", "凛音とうか", "凜音桃花|lyth|rinne toka" },
            new[] { "水川堇", "水川スミレ", "水川菫|scj|mizukawa sumire" },
            new[] { "水川润", "水川潤", "scr|mizukawa jun" },
            new[] { "东凛", "東凛", "東凜|dl|azuma rin" },
            new[] { "美咲佳奈", "美咲かんな", "mxjn|misaki kanna" },
            new[] { "长濑麻美", "長瀬麻美", "長瀨麻美|clmm|nagase mami" },
            new[] { "天马唯", "天馬ゆい", "tmw|tenma yui" },
            new[] { "东条夏", "東條なつ", "djx|tojo natsu" },
            new[] { "枢木葵", "枢木あおい", "樞木葵|smk|kururugi aoi" },
            new[] { "永濑唯", "永瀬ゆい", "ylw|nagase yui" },
            new[] { "根尾朱里", "根尾あかり", "gwzl|neo akari" },
            new[] { "工藤拉拉", "工藤ララ", "gtll|kudo rara" },
            new[] { "冬爱琴音", "冬愛ことね", "daqy|toai kotone" },
            new[] { "花音丽", "花音うらら", "花音麗|hyl|kanon urara" },
            new[] { "柏木小夏", "柏木こなつ", "bmxx|kashiwagi konatsu" },
            new[] { "花狩舞", "花狩まい", "hsw|hanakari mai" },
            new[] { "小花暖", "小花のん", "xhn|obana non" },
            new[] { "蓝芽水月", "藍芽みずき", "lmsy|aime mizuki" },
            new[] { "月乃露娜", "月乃ルナ", "ynln|tsukino luna" },
            new[] { "月野江翠", "月野江すい", "yyjc|tsukinoe sui" },
            new[] { "百永纱里奈", "百永さりな", "百永紗里奈|bysln|momonaga sarina" },
            new[] { "南条彩", "南條彩", "ntc|nanjo aya" },
            new[] { "黑木玲奈", "黒木れいな", "hmln|kuroki reina" },
            new[] { "樱萌子", "桜もこ", "櫻萌子|ymz|sakura moko" },
            new[] { "小仓七海", "小倉七海", "xcqh|ogura nanami" },
            new[] { "安位薰", "安位薫", "awx|yasui kaoru" },
            new[] { "新村晶", "新村あかり", "xcj|niimura akari" },
            new[] { "通野未帆", "通野未帆", "tywf|tono miho" },
            new[] { "莲实克蕾儿", "蓮実クレア", "蓮實克蕾兒|lskle|hasumi kurea" },
            new[] { "水野朝阳", "水野朝陽", "sycy|mizuno asahi" },
            new[] { "佐山爱", "佐山愛", "zsa|sayama ai" },
            new[] { "君岛美绪", "君島みお", "君島美緒|jdmx|kimijima mio" },
            new[] { "初川南", "初川みなみ", "ccn|hatsukawa minami" },
            new[] { "园田美樱", "園田みおん", "園田美櫻|ytmy|sonoda mion" },
            new[] { "松本菜奈实", "松本菜奈実", "松本菜奈實|sbccs|matsumoto nanami" },
            new[] { "稻场流花", "稲場るか", "稻場流花|dclh|inaba ruka" },
            new[] { "夕美紫苑", "夕美しおん", "xmzy|yumi shion" },
            new[] { "春菜华", "春菜はな", "春菜華|cch|haruna hana" },
            new[] { "Hitomi", "Hitomi", "田中瞳|hitomi|tzt" },
            new[] { "宝田萌奈美", "宝田もなみ", "寶田萌奈美|btmnm|takarada monami" },
            new[] { "水原美园", "水原みその", "水原美園|symy|mizuhara misono" },
            new[] { "有冈美羽", "有岡みう", "ygmy|arioka miu" },
            new[] { "铃木心春", "鈴木心春", "lmxc|suzuki koharu" },
            new[] { "彩美旬果", "彩美旬果", "cmxg|ayami shunka" },
            new[] { "古川伊织", "古川いおり", "古川伊織|gcyz|kogawa iori" },
            new[] { "户田真琴", "戸田真琴", "戶田真琴|htzq|toda makoto" },
            new[] { "上原亚衣", "上原亜衣", "上原亞衣|syyi|uehara ai" },
            new[] { "明日花绮罗", "明日花キララ", "明日花綺羅|mrhql|asuka kirara" },
            new[] { "吉泽明步", "吉沢明歩", "吉澤明步|jzmb|yoshizawa akiho" },
            new[] { "苍井空", "蒼井そら", "cjk|aoi sora" },
            new[] { "桃谷绘里香", "桃谷エリカ", "桃谷繪里香|tghlx|momotani erika" },
            new[] { "蕾", "つぼみ", "tsubomi" },
            new[] { "成濑心美", "成瀬心美", "成瀨心美|clxm|naruse kokomi" }
        };

        public static List<ActressSuggestion> SearchLocal(string query, int limit)
        {
            var outList = new List<ActressSuggestion>();
            if (string.IsNullOrWhiteSpace(query)) return outList;
            string q = query.Trim().ToLowerInvariant();
            var scored = new List<Tuple<int, ActressSuggestion>>();

            foreach (var row in LocalDb)
            {
                string cn = row[0], jp = row[1], aliases = row[2];
                int score = MatchScore(q, cn, jp, aliases);
                if (score > 0)
                {
                    string note = BuildAliasHint(cn, jp, aliases, q);
                    scored.Add(Tuple.Create(score, new ActressSuggestion { CnName = cn, JpName = jp, Note = note, IsOnline = false }));
                }
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in scored.OrderByDescending(x => x.Item1))
            {
                if (seen.Add(item.Item2.JpName))
                {
                    outList.Add(item.Item2);
                    if (outList.Count >= limit) break;
                }
            }
            return outList;
        }

        public static List<ActressSuggestion> SearchOnline(string query, HashSet<string> excludeJp, int limit)
        {
            var found = new Dictionary<string, ActressSuggestion>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(query)) return new List<ActressSuggestion>();
            string q = query.Trim();
            string qLower = q.ToLowerInvariant();

            try
            {
                string url = "https://zh.wikipedia.org/w/api.php?action=query&generator=search&gsrsearch="
                    + Uri.EscapeDataString(q + " AV女优")
                    + "&gsrlimit=6&prop=langlinks&lllang=ja&format=json&variant=zh-cn";
                string json = HttpGetSimple(url, false);
                if (!string.IsNullOrEmpty(json))
                {
                    var js = new JavaScriptSerializer();
                    var root = js.DeserializeObject(json) as Dictionary<string, object>;
                    if (root != null && root.ContainsKey("query"))
                    {
                        var qObj = root["query"] as Dictionary<string, object>;
                        var pages = qObj != null && qObj.ContainsKey("pages") ? qObj["pages"] as Dictionary<string, object> : null;
                        if (pages != null)
                        {
                            foreach (var kv in pages)
                            {
                                var page = kv.Value as Dictionary<string, object>;
                                if (page == null || !page.ContainsKey("title") || !page.ContainsKey("langlinks")) continue;
                                string cnTitle = CleanTitle(Convert.ToString(page["title"]));
                                var lls = page["langlinks"] as object[];
                                if (lls == null || lls.Length == 0) continue;
                                var ll0 = lls[0] as Dictionary<string, object>;
                                if (ll0 == null || !ll0.ContainsKey("*")) continue;
                                string jpTitle = CleanTitle(Convert.ToString(ll0["*"]));
                                if (string.IsNullOrEmpty(cnTitle) || string.IsNullOrEmpty(jpTitle)) continue;
                                if (excludeJp != null && excludeJp.Contains(jpTitle)) continue;
                                if (cnTitle.ToLowerInvariant().IndexOf(qLower, StringComparison.Ordinal) < 0
                                    && jpTitle.ToLowerInvariant().IndexOf(qLower, StringComparison.Ordinal) < 0
                                    && !ContainsAnyChar(cnTitle, q) && !ContainsAnyChar(jpTitle, q))
                                    continue;
                                if (!found.ContainsKey(jpTitle))
                                    found[jpTitle] = new ActressSuggestion { CnName = cnTitle, JpName = jpTitle, Note = "维基匹配", IsOnline = true };
                            }
                        }
                    }
                }
            }
            catch { }

            if (found.Count < limit)
            {
                try
                {
                    string url = "https://www.dmm.co.jp/mono/dvd/-/search/=/searchstr=" + Uri.EscapeDataString(q) + "/";
                    string html = HttpGetSimple(url, true);
                    if (!string.IsNullOrEmpty(html))
                    {
                        var matches = Regex.Matches(html, @"<p\s+class=""sublink""[^>]*>\s*<a[^>]*>([^<]+)</a>", RegexOptions.IgnoreCase);
                        foreach (Match m in matches)
                        {
                            if (found.Count >= limit) break;
                            string raw = Regex.Replace(m.Groups[1].Value, "<[^>]+>", "").Trim();
                            if (string.IsNullOrEmpty(raw) || raw.Length > 24 || raw.Contains("他") || raw.Contains("一覧")) continue;
                            if (excludeJp != null && excludeJp.Contains(raw)) continue;
                            if (raw.ToLowerInvariant().IndexOf(qLower, StringComparison.Ordinal) < 0 && !ContainsAnyChar(raw, q)) continue;
                            if (!found.ContainsKey(raw))
                                found[raw] = new ActressSuggestion { CnName = raw, JpName = raw, Note = "DMM官方名", IsOnline = true };
                        }
                    }
                }
                catch { }
            }

            return found.Values.Take(limit).ToList();
        }

        static string HttpGetSimple(string url, bool dmmCookie)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36";
            req.Timeout = 5000;
            req.ReadWriteTimeout = 5000;
            if (dmmCookie) req.Headers.Add("Cookie", "age_check_done=1");
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        static string CleanTitle(string s)
        {
            return Regex.Replace(s ?? "", @"\s*[（(][^）)]*[）)]\s*$", "").Trim();
        }

        static bool ContainsAnyChar(string text, string query)
        {
            foreach (char c in query)
                if (!char.IsWhiteSpace(c) && text.IndexOf(c) >= 0) return true;
            return false;
        }

        static int MatchScore(string q, string cn, string jp, string aliases)
        {
            string cnL = cn.ToLowerInvariant(), jpL = jp.ToLowerInvariant();
            if (cnL == q || jpL == q) return 100;
            if (cnL.StartsWith(q) || jpL.StartsWith(q)) return 85;
            if (cnL.Contains(q) || jpL.Contains(q)) return 65;
            if (!string.IsNullOrEmpty(aliases))
            {
                foreach (var p in aliases.ToLowerInvariant().Split('|'))
                {
                    if (string.IsNullOrEmpty(p)) continue;
                    if (p == q) return 90;
                    if (p.StartsWith(q)) return 75;
                    if (p.Contains(q)) return 50;
                }
            }
            return 0;
        }

        static string BuildAliasHint(string cn, string jp, string aliases, string q)
        {
            if (string.IsNullOrEmpty(aliases)) return "";
            foreach (var p in aliases.Split('|'))
            {
                if (string.IsNullOrEmpty(p) || p == cn || p == jp) continue;
                if (!Regex.IsMatch(p, @"^[a-zA-Z0-9\s]+$") && p.ToLowerInvariant().Contains(q))
                    return "别名:" + p;
            }
            return "";
        }
    }

    public class ManageActressesForm : Form
    {
        public List<ActressInfo> ResultList { get; private set; }
        List<ActressInfo> workingList;
        DataGridView dgv;
        TextBox txtName, txtJpName, txtUrl;
        Label lblCount, lblSuggestHeader;
        ListBox lstSuggest;
        System.Windows.Forms.Timer suggestDebounceTimer;
        bool suppressSuggest = false;
        int suggestSeq = 0;
        string pendingSuggestQuery = "";

        public ManageActressesForm(WatchlistData wl)
        {
            AutoScaleMode = AutoScaleMode.None;
            Text = "自定义追踪女优名单（支持增删、改名与排序）";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Size = UiScale.Sz(900, 660);
            MinimumSize = UiScale.Sz(820, 560);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Microsoft YaHei UI", 10f);
            BackColor = Color.FromArgb(248, 250, 252);

            workingList = (wl.top20 ?? new List<ActressInfo>())
                .Select((a, idx) => new ActressInfo
                {
                    rank = idx + 1,
                    name = a.name ?? "",
                    jpName = string.IsNullOrWhiteSpace(a.jpName) ? (a.name ?? "") : a.jpName,
                    modelUrl = a.modelUrl ?? "-"
                }).ToList();

            BuildUI();
            BindGrid(0);
        }

        void BuildUI()
        {
            var topBar = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                BackColor = Color.White,
                Padding = UiScale.P(14, 10, 14, 10)
            };
            topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            lblCount = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 41, 59)
            };

            var topBtns = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            var btnReset = MakeBtn("恢复默认 Top 20", Color.FromArgb(241, 245, 249), Color.FromArgb(180, 83, 9));
            btnReset.Click += (s, e) =>
            {
                if (MessageBox.Show("确定恢复为最初历史记录分析出的默认 Top 20 名单吗？（不会影响已看去重记录）", "确认恢复", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    workingList = Program.CreateDefaultWatchlist().top20;
                    BindGrid(0);
                }
            };

            var btnOpenJson = MakeBtn("高级：打开 JSON", Color.FromArgb(241, 245, 249), Color.FromArgb(51, 65, 85));
            btnOpenJson.Click += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo(Program.WatchlistPath) { UseShellExecute = true }); }
                catch (Exception ex) { MessageBox.Show("无法打开文件：" + ex.Message); }
            };

            topBtns.Controls.Add(btnReset);
            topBtns.Controls.Add(btnOpenJson);
            topBar.Controls.Add(lblCount, 0, 0);
            topBar.Controls.Add(topBtns, 1, 0);

            dgv = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.None,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                GridColor = Color.FromArgb(226, 232, 240),
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                ReadOnly = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight = UiScale.S(40),
                AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = Color.FromArgb(248, 250, 252),
                    Padding = UiScale.P(8, 6, 8, 6)
                }
            };
            dgv.RowTemplate.Height = UiScale.S(42);
            dgv.DefaultCellStyle = new DataGridViewCellStyle
            {
                Font = new Font("Microsoft YaHei UI", 10f),
                ForeColor = Color.FromArgb(30, 41, 59),
                SelectionBackColor = Color.FromArgb(219, 234, 254),
                SelectionForeColor = Color.FromArgb(15, 23, 42),
                Padding = UiScale.P(8, 6, 8, 6),
                Alignment = DataGridViewContentAlignment.MiddleLeft
            };
            dgv.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                Padding = UiScale.P(8, 6, 8, 6)
            };
            dgv.EnableHeadersVisualStyles = false;
            dgv.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rank", HeaderText = "排序", FillWeight = 10 });
            dgv.Columns.Add(new DataGridViewTextBoxColumn { Name = "DisplayName", HeaderText = "显示名（中文/备注）", FillWeight = 26 });
            dgv.Columns.Add(new DataGridViewTextBoxColumn { Name = "JpName", HeaderText = "日文检索名（用于查新片）", FillWeight = 26 });
            dgv.Columns.Add(new DataGridViewTextBoxColumn { Name = "Url", HeaderText = "Jable 主页链接（选填）", FillWeight = 38 });
            dgv.SelectionChanged += (s, e) => LoadSelectedToInputs();

            var editPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                ColumnCount = 4,
                RowCount = 6,
                BackColor = Color.FromArgb(241, 245, 249),
                Padding = UiScale.P(14, 12, 14, 12)
            };
            editPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            editPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            editPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            editPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

            var lbl1 = new Label { Text = "显示名：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 6, 6, 8) };
            txtName = new TextBox { Dock = DockStyle.Fill, Margin = UiScale.P(0, 2, 16, 8) };

            var lbl2 = new Label { Text = "日文检索名：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 6, 6, 8) };
            txtJpName = new TextBox { Dock = DockStyle.Fill, Margin = UiScale.P(0, 2, 0, 8) };

            lblSuggestHeader = new Label
            {
                AutoSize = true,
                Visible = false,
                ForeColor = Color.FromArgb(219, 39, 119),
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
                Margin = UiScale.P(0, 0, 0, 4),
                Text = "联想建议（点击自动补充中文全名与日文全名）："
            };
            lstSuggest = new ListBox
            {
                Dock = DockStyle.Fill,
                Visible = false,
                Height = UiScale.S(110),
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(30, 41, 59),
                Font = new Font("Microsoft YaHei UI", 9.5f),
                Margin = UiScale.P(0, 0, 0, 8)
            };
            lstSuggest.Click += (s, e) => ApplySelectedSuggestion();
            lstSuggest.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { ApplySelectedSuggestion(); e.Handled = true; } };

            suggestDebounceTimer = new System.Windows.Forms.Timer { Interval = 350 };
            suggestDebounceTimer.Tick += (s, e) =>
            {
                suggestDebounceTimer.Stop();
                TriggerOnlineSuggest(pendingSuggestQuery, suggestSeq);
            };
            FormClosed += (s, e) => { if (suggestDebounceTimer != null) suggestDebounceTimer.Dispose(); };

            txtName.TextChanged += (s, e) => OnSuggestInputChanged(txtName.Text);
            txtJpName.TextChanged += (s, e) => OnSuggestInputChanged(txtJpName.Text);

            var lbl3 = new Label { Text = "主页链接：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 6, 6, 8) };
            txtUrl = new TextBox { Dock = DockStyle.Fill, Margin = UiScale.P(0, 2, 0, 8) };

            var lblTip = new Label
            {
                AutoSize = true,
                ForeColor = Color.FromArgb(100, 116, 139),
                Margin = UiScale.P(0, 2, 0, 10),
                Text = "提示：输入中文、日文、曾用名或拼音首字母（如「凪」「桥本」「msyy」）即可联想并自动补全中/日文全名"
            };

            var actionBar = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var leftActions = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = Padding.Empty };
            var btnAdd = MakeBtn("新增女优", Color.FromArgb(16, 185, 129), Color.White);
            btnAdd.Click += (s, e) => AddActress();

            var btnUpdate = MakeBtn("修改选中", Color.FromArgb(37, 99, 235), Color.White);
            btnUpdate.Click += (s, e) => UpdateSelected();

            var btnUp = MakeBtn("上移", Color.White, Color.FromArgb(30, 41, 59));
            btnUp.Click += (s, e) => MoveSelected(-1);

            var btnDown = MakeBtn("下移", Color.White, Color.FromArgb(30, 41, 59));
            btnDown.Click += (s, e) => MoveSelected(1);

            var btnDel = MakeBtn("删除选中", Color.FromArgb(239, 68, 68), Color.White);
            btnDel.Click += (s, e) => DeleteSelected();

            leftActions.Controls.AddRange(new Control[] { btnAdd, btnUpdate, btnUp, btnDown, btnDel });

            var rightActions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            var btnSaveClose = MakeBtn("保存名单并关闭", Color.FromArgb(37, 99, 235), Color.White);
            btnSaveClose.Click += (s, e) =>
            {
                if (workingList.Count == 0)
                {
                    MessageBox.Show("名单不能为空，请至少保留一位女优。", "提示");
                    return;
                }
                ResultList = workingList;
                DialogResult = DialogResult.OK;
                Close();
            };

            var btnCancel = MakeBtn("取消", Color.White, Color.FromArgb(51, 65, 85));
            btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

            rightActions.Controls.Add(btnSaveClose);
            rightActions.Controls.Add(btnCancel);

            actionBar.Controls.Add(leftActions, 0, 0);
            actionBar.Controls.Add(rightActions, 1, 0);

            editPanel.Controls.Add(lbl1, 0, 0);
            editPanel.Controls.Add(txtName, 1, 0);
            editPanel.Controls.Add(lbl2, 2, 0);
            editPanel.Controls.Add(txtJpName, 3, 0);
            editPanel.Controls.Add(lblSuggestHeader, 0, 1);
            editPanel.SetColumnSpan(lblSuggestHeader, 4);
            editPanel.Controls.Add(lstSuggest, 0, 2);
            editPanel.SetColumnSpan(lstSuggest, 4);
            editPanel.Controls.Add(lbl3, 0, 3);
            editPanel.Controls.Add(txtUrl, 1, 3);
            editPanel.SetColumnSpan(txtUrl, 3);
            editPanel.Controls.Add(lblTip, 0, 4);
            editPanel.SetColumnSpan(lblTip, 4);
            editPanel.Controls.Add(actionBar, 0, 5);
            editPanel.SetColumnSpan(actionBar, 4);

            Controls.Add(dgv);
            Controls.Add(topBar);
            Controls.Add(editPanel);
        }

        Button MakeBtn(string text, Color bg, Color fg)
        {
            var b = new Button
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = UiScale.Sz(0, 36),
                Padding = UiScale.P(12, 5, 12, 5),
                FlatStyle = FlatStyle.Flat,
                BackColor = bg,
                ForeColor = fg,
                Cursor = Cursors.Hand,
                Margin = UiScale.P(0, 0, 8, 4)
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            b.FlatAppearance.BorderSize = (bg == Color.White || bg == Color.FromArgb(241, 245, 249)) ? 1 : 0;
            return b;
        }

        int SelectedIndex()
        {
            if (dgv.SelectedRows.Count == 0) return -1;
            return dgv.SelectedRows[0].Index;
        }

        void BindGrid(int selectIdx)
        {
            dgv.Rows.Clear();
            for (int i = 0; i < workingList.Count; i++)
            {
                workingList[i].rank = i + 1;
                var a = workingList[i];
                int rIdx = dgv.Rows.Add("#" + a.rank, a.name, a.jpName, a.modelUrl);
                dgv.Rows[rIdx].Height = UiScale.S(42);
            }
            lblCount.Text = string.Format("当前自定义名单：共 {0} 位女优（数量不限，可自由增删排序）", workingList.Count);
            if (workingList.Count > 0)
            {
                int idx = Math.Max(0, Math.Min(selectIdx, workingList.Count - 1));
                dgv.Rows[idx].Selected = true;
                dgv.FirstDisplayedScrollingRowIndex = Math.Max(0, idx - 3);
                LoadSelectedToInputs();
            }
            else
            {
                txtName.Text = "";
                txtJpName.Text = "";
                txtUrl.Text = "";
            }
        }

        void LoadSelectedToInputs()
        {
            int idx = SelectedIndex();
            if (idx < 0 || idx >= workingList.Count) return;
            var a = workingList[idx];
            suppressSuggest = true;
            try
            {
                txtName.Text = a.name ?? "";
                txtJpName.Text = a.jpName ?? "";
                txtUrl.Text = (a.modelUrl == "-" ? "" : a.modelUrl) ?? "";
                HideSuggestions();
            }
            finally { suppressSuggest = false; }
        }

        void HideSuggestions()
        {
            suggestSeq++;
            if (suggestDebounceTimer != null) suggestDebounceTimer.Stop();
            if (lblSuggestHeader != null) lblSuggestHeader.Visible = false;
            if (lstSuggest != null) { lstSuggest.Visible = false; lstSuggest.Items.Clear(); }
        }

        void OnSuggestInputChanged(string rawText)
        {
            if (suppressSuggest) return;
            string q = (rawText ?? "").Trim();
            suggestSeq++;
            int mySeq = suggestSeq;
            suggestDebounceTimer.Stop();

            if (string.IsNullOrEmpty(q))
            {
                HideSuggestions();
                return;
            }

            var local = ActressSuggester.SearchLocal(q, 6);
            lstSuggest.Items.Clear();
            foreach (var item in local) lstSuggest.Items.Add(item);

            if (local.Count > 0)
            {
                lblSuggestHeader.Text = "联想建议（点击自动补充中文全名与日文全名）：";
                lblSuggestHeader.Visible = true;
                lstSuggest.Visible = true;
            }
            else
            {
                lblSuggestHeader.Text = "正在联网联想「" + q + "」...";
                lblSuggestHeader.Visible = true;
                lstSuggest.Visible = false;
            }

            if (local.Count < 5)
            {
                pendingSuggestQuery = q;
                suggestDebounceTimer.Start();
            }
        }

        void TriggerOnlineSuggest(string q, int mySeq)
        {
            if (string.IsNullOrWhiteSpace(q)) return;
            var existingJp = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var obj in lstSuggest.Items)
            {
                var sug = obj as ActressSuggestion;
                if (sug != null) existingJp.Add(sug.JpName);
            }

            Task.Run(() =>
            {
                var online = ActressSuggester.SearchOnline(q, existingJp, 5);
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((Action)(() =>
                {
                    if (IsDisposed || suggestSeq != mySeq) return;
                    foreach (var item in online) lstSuggest.Items.Add(item);
                    if (lstSuggest.Items.Count > 0)
                    {
                        lblSuggestHeader.Text = "联想建议（点击自动补充中文全名与日文全名）：";
                        lblSuggestHeader.Visible = true;
                        lstSuggest.Visible = true;
                    }
                    else
                    {
                        lblSuggestHeader.Visible = false;
                        lstSuggest.Visible = false;
                    }
                }));
            });
        }

        void ApplySelectedSuggestion()
        {
            var sug = lstSuggest.SelectedItem as ActressSuggestion;
            if (sug == null) return;
            suppressSuggest = true;
            try
            {
                txtName.Text = sug.CnName;
                txtJpName.Text = sug.JpName;
                HideSuggestions();
            }
            finally { suppressSuggest = false; }
        }

        void AddActress()
        {
            string name = (txtName.Text ?? "").Trim();
            string jp = (txtJpName.Text ?? "").Trim();
            string url = (txtUrl.Text ?? "").Trim();
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(jp))
            {
                MessageBox.Show("请至少填写「显示名」或「日文检索名」。", "提示");
                return;
            }
            if (string.IsNullOrEmpty(name)) name = jp;
            if (string.IsNullOrEmpty(jp)) jp = name;
            if (string.IsNullOrEmpty(url)) url = "-";

            if (workingList.Any(x => string.Equals(x.jpName, jp, StringComparison.OrdinalIgnoreCase) || string.Equals(x.name, name, StringComparison.OrdinalIgnoreCase)))
            {
                if (MessageBox.Show("名单中似乎已有同名女优「" + name + "」，仍要继续添加吗？", "重复提示", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
            }

            workingList.Add(new ActressInfo { rank = workingList.Count + 1, name = name, jpName = jp, modelUrl = url });
            BindGrid(workingList.Count - 1);
        }

        void UpdateSelected()
        {
            int idx = SelectedIndex();
            if (idx < 0 || idx >= workingList.Count)
            {
                MessageBox.Show("请先在上方列表中选中一位女优。", "提示");
                return;
            }
            string name = (txtName.Text ?? "").Trim();
            string jp = (txtJpName.Text ?? "").Trim();
            string url = (txtUrl.Text ?? "").Trim();
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(jp))
            {
                MessageBox.Show("显示名与日文检索名不能同时为空。", "提示");
                return;
            }
            workingList[idx].name = string.IsNullOrEmpty(name) ? jp : name;
            workingList[idx].jpName = string.IsNullOrEmpty(jp) ? name : jp;
            workingList[idx].modelUrl = string.IsNullOrEmpty(url) ? "-" : url;
            BindGrid(idx);
        }

        void MoveSelected(int delta)
        {
            int idx = SelectedIndex();
            int target = idx + delta;
            if (idx < 0 || target < 0 || target >= workingList.Count) return;
            var tmp = workingList[idx];
            workingList[idx] = workingList[target];
            workingList[target] = tmp;
            BindGrid(target);
        }

        void DeleteSelected()
        {
            int idx = SelectedIndex();
            if (idx < 0 || idx >= workingList.Count) return;
            var a = workingList[idx];
            if (MessageBox.Show("确定从追踪名单中移除「" + a.name + "」吗？", "确认删除", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                workingList.RemoveAt(idx);
                BindGrid(idx);
            }
        }
    }
}
