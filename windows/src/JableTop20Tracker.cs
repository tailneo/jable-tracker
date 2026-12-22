using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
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
        public int maxPerActress { get; set; }

        public PushConfig()
        {
            channel = "none";
            tokenOrUrl = "";
            autoMarkSeen = false;
            includeUpcoming = true;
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
        public string StatusTag { get; set; } // "新作", "预约", "近期"
        public string ReleaseDate { get; set; }
        public string Source { get; set; }
        public string DetailUrl { get; set; }
        public string CoverUrl { get; set; }
        public string JableUrl { get { return "https://jable.tv/videos/" + Code.ToLowerInvariant() + "/"; } }
        public bool IsNew { get; set; }
    }

    static class Program
    {
        public static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory;
        public static readonly string WatchlistPath = Path.Combine(BaseDir, "watchlist.json");
        public static readonly string ConfigPath = Path.Combine(BaseDir, "push_config.json");
        public static readonly string ReportPath = Path.Combine(BaseDir, "latest_report.html");
        public static readonly string LogPath = Path.Combine(BaseDir, "last_run.log");

        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = 16;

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
            logs.Add("[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] 开始后台检查 Top 20 女优新片...");
            try
            {
                var wl = LoadWatchlist();
                var cfg = LoadConfig();
                var items = Fetcher.FetchAll(wl, cfg, null, msg => logs.Add(msg));
                var newItems = items.Where(x => x.IsNew).ToList();
                logs.Add(string.Format("扫描完成：共抓取 {0} 条近期作品，其中未看过的新片 {1} 条。", items.Count, newItems.Count));

                if (newItems.Count > 0)
                {
                    ReportGenerator.GenerateHtml(newItems, items.Count, ReportPath);
                    foreach (var it in newItems)
                    {
                        if (!wl.seenVideoCodes.Contains(it.Code, StringComparer.OrdinalIgnoreCase))
                            wl.seenVideoCodes.Add(it.Code);
                    }
                    SaveWatchlist(wl);

                    if (!string.IsNullOrWhiteSpace(cfg.tokenOrUrl) && cfg.channel != "none")
                    {
                        string pushRes = Pusher.Push(cfg, newItems);
                        logs.Add("外部推送结果：" + pushRes);
                    }

                    if (!consoleOut)
                    {
                        ShowTrayNotification(
                            string.Format("发现 {0} 部 Top 20 女优新片！", newItems.Count),
                            string.Join("、", newItems.Take(5).Select(x => x.ActressName + " " + x.Code)) + (newItems.Count > 5 ? " 等" : "")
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

        static string HttpGet(string url, string cookie)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = 12000;
            req.ReadWriteTimeout = 12000;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
            req.Accept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";
            req.Headers.Add("Accept-Language", "ja-JP,ja;q=0.9,zh-CN;q=0.8,en;q=0.7");
            if (!string.IsNullOrEmpty(cookie)) req.Headers.Add("Cookie", cookie);

            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var stream = resp.GetResponseStream())
            using (var sr = new StreamReader(stream, Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        static string CleanText(string s)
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

            // Source 1: DMM Official DVD Catalog (sorted by date)
            try
            {
                string dmmUrl = "https://www.dmm.co.jp/mono/dvd/-/search/=/searchstr=" + Uri.EscapeDataString(queryName) + "/sort=date/";
                string html = HttpGet(dmmUrl, "age_check_done=1");
                int added = 0;
                foreach (Match liM in RxLi.Matches(html))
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
            catch (Exception ex)
            {
                if (log != null) log(string.Format("[{0}] DMM 查询失败: {1}", actress.name, ex.Message));
            }

            // Source 2: AV-Wiki (great for digital releases & clean codes)
            try
            {
                string avwUrl = "https://av-wiki.net/?s=" + Uri.EscapeDataString(queryName);
                string html = HttpGet(avwUrl, "");
                int added = 0;
                foreach (Match artM in RxAvWikiArticle.Matches(html))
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
            catch (Exception ex)
            {
                if (log != null) log(string.Format("[{0}] AV-Wiki 查询失败: {1}", actress.name, ex.Message));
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

            // Parallel with bounded concurrency (4 threads) to be fast yet polite
            var sem = new SemaphoreSlim(4);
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
                    merged[item.Code] = item;
                }
            }

            return merged.Values
                .OrderByDescending(x => x.IsNew)
                .ThenBy(x => x.ActressRank)
                .ThenByDescending(x => x.ReleaseDate)
                .ToList();
        }
    }

    static class Pusher
    {
        public static string Push(PushConfig cfg, List<VideoItem> items)
        {
            if (cfg == null || cfg.channel == "none" || string.IsNullOrWhiteSpace(cfg.tokenOrUrl))
                return "未配置微信推送通道";

            string title = string.Format("Jable Top 20 发现 {0} 部新片 ({1})", items.Count, DateTime.Now.ToString("MM-dd"));
            var md = new StringBuilder();
            md.AppendLine(string.Format("### 发现 {0} 部 Top 20 女优新片", items.Count));
            md.AppendLine();
            foreach (var it in items.Take(30))
            {
                md.AppendLine(string.Format("- **#{0} {1}** | `{2}` ({3} {4})", it.ActressRank, it.ActressName, it.Code, it.StatusTag, it.ReleaseDate));
                md.AppendLine(string.Format("  {0}", it.Title));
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

        public static void GenerateHtml(List<VideoItem> items, int totalScanned, string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html><html lang='zh-CN'><head><meta charset='utf-8'>");
            sb.AppendLine("<title>Jable Top 20 新片报告</title>");
            sb.AppendLine("<style>");
            sb.AppendLine("body{font-family:'Microsoft YaHei UI',system-ui,sans-serif;background:#0f172a;color:#e2e8f0;margin:0;padding:24px;}");
            sb.AppendLine(".wrap{max-width:1100px;margin:0 auto;}");
            sb.AppendLine("h1{margin:0 0 8px;font-size:24px;color:#f8fafc;}");
            sb.AppendLine(".meta{color:#94a3b8;margin-bottom:20px;font-size:14px;}");
            sb.AppendLine(".grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(320px,1fr));gap:16px;}");
            sb.AppendLine(".card{background:#1e293b;border:1px solid #334155;border-radius:12px;overflow:hidden;display:flex;flex-direction:column;}");
            sb.AppendLine(".card-top{display:flex;gap:12px;padding:12px;}");
            sb.AppendLine(".cover{width:96px;height:132px;object-fit:cover;border-radius:6px;background:#0f172a;flex-shrink:0;}");
            sb.AppendLine(".info{flex:1;min-width:0;}");
            sb.AppendLine(".badge{display:inline-block;padding:2px 8px;border-radius:999px;font-size:12px;font-weight:600;margin-right:6px;}");
            sb.AppendLine(".b-new{background:#16a34a;color:#fff;} .b-old{background:#475569;color:#e2e8f0;} .b-res{background:#d97706;color:#fff;}");
            sb.AppendLine(".code{font-family:Consolas,monospace;font-size:15px;font-weight:700;color:#38bdf8;}");
            sb.AppendLine(".actress{font-size:14px;color:#f472b6;font-weight:600;margin:4px 0;}");
            sb.AppendLine(".title{font-size:13px;color:#cbd5e1;line-height:1.45;display:-webkit-box;-webkit-line-clamp:3;-webkit-box-orient:vertical;overflow:hidden;}");
            sb.AppendLine(".date{font-size:12px;color:#94a3b8;margin-top:6px;}");
            sb.AppendLine(".actions{display:flex;border-top:1px solid #334155;}");
            sb.AppendLine(".actions a{flex:1;text-align:center;padding:9px;text-decoration:none;font-size:13px;font-weight:600;color:#38bdf8;}");
            sb.AppendLine(".actions a:hover{background:#334155;} .actions a+a{border-left:1px solid #334155;color:#94a3b8;}");
            sb.AppendLine("</style></head><body><div class='wrap'>");
            sb.AppendLine("<h1>Jable Top 20 女优新片追踪报告</h1>");
            sb.AppendLine(string.Format("<div class='meta'>生成时间：{0} ｜ 当前展示 {1} 条（本次共扫描 {2} 条近期作品）</div>",
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), items.Count, totalScanned));
            sb.AppendLine("<div class='grid'>");
            foreach (var it in items)
            {
                string badgeCls = it.IsNew ? "b-new" : "b-old";
                string badgeTxt = it.IsNew ? "未看新片" : "已看过";
                sb.AppendLine("<div class='card'><div class='card-top'>");
                if (!string.IsNullOrEmpty(it.CoverUrl))
                    sb.AppendLine(string.Format("<img class='cover' src='{0}' loading='lazy' alt='{1}'>", Esc(it.CoverUrl), Esc(it.Code)));
                sb.AppendLine("<div class='info'>");
                sb.AppendLine(string.Format("<div><span class='badge {0}'>{1}</span><span class='badge b-res'>{2}</span><span class='code'>{3}</span></div>",
                    badgeCls, badgeTxt, Esc(it.StatusTag), Esc(it.Code)));
                sb.AppendLine(string.Format("<div class='actress'>#{0} {1}</div>", it.ActressRank, Esc(it.ActressName)));
                sb.AppendLine(string.Format("<div class='title'>{0}</div>", Esc(it.Title)));
                sb.AppendLine(string.Format("<div class='date'>发售/状态：{0} ｜ 来源：{1}</div>", Esc(it.ReleaseDate), Esc(it.Source)));
                sb.AppendLine("</div></div>");
                sb.AppendLine(string.Format("<div class='actions'><a href='{0}' target='_blank'>打开 Jable 观看</a><a href='{1}' target='_blank'>查看来源详情</a></div>",
                    Esc(it.JableUrl), Esc(it.DetailUrl)));
                sb.AppendLine("</div>");
            }
            sb.AppendLine("</div></div></body></html>");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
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
        Button btnCheck, btnMarkSeen, btnPush, btnReport, btnEditList, btnSchedule;
        CheckBox chkOnlyNew, chkUpcoming;
        TextBox txtFilter;
        ProgressBar progressBar;
        Label lblStatus;
        DataGridView grid;

        WatchlistData watchlist;
        PushConfig config;
        List<VideoItem> allItems = new List<VideoItem>();
        bool isRunning = false;

        public MainForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            Text = "Jable Top 20 女优新片推送助手（便携版）";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Size = UiScale.Sz(1160, 740);
            MinimumSize = UiScale.Sz(920, 560);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 10f);
            BackColor = Color.FromArgb(248, 250, 252);

            watchlist = Program.LoadWatchlist();
            config = Program.LoadConfig();

            BuildUI();
            UpdateStatus(string.Format("就绪：已加载 {0} 位女优，已去重 {1} 个历史番号。正在自动启动检查...", watchlist.top20.Count, watchlist.seenVideoCodes.Count));
            Shown += async (s, e) => await RunCheckAsync();
        }

        void BuildUI()
        {
            var topPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = UiScale.P(14, 12, 14, 10),
                BackColor = Color.White,
                WrapContents = true
            };

            btnCheck = MakeButton("立即检查新片", Color.FromArgb(37, 99, 235), Color.White);
            btnCheck.Click += async (s, e) => await RunCheckAsync();

            btnMarkSeen = MakeButton("标记新片为已推送", Color.FromArgb(16, 185, 129), Color.White);
            btnMarkSeen.Enabled = false;
            btnMarkSeen.Click += (s, e) => MarkAllNewAsSeen();

            btnPush = MakeButton("微信推送配置/发送", Color.FromArgb(241, 245, 249), Color.FromArgb(30, 41, 59));
            btnPush.Click += (s, e) => OpenPushDialog();

            btnReport = MakeButton("打开网页报告", Color.FromArgb(241, 245, 249), Color.FromArgb(30, 41, 59));
            btnReport.Click += (s, e) => OpenHtmlReport();

            btnEditList = MakeButton("自定义女优名单", Color.FromArgb(241, 245, 249), Color.FromArgb(30, 41, 59));
            btnEditList.Click += async (s, e) => await OpenManageActressesDialogAsync();

            btnSchedule = MakeButton("本机每天20:00定时", Color.FromArgb(241, 245, 249), Color.FromArgb(30, 41, 59));
            btnSchedule.Click += (s, e) => ToggleWindowsSchedule();

            topPanel.Controls.AddRange(new Control[] { btnCheck, btnMarkSeen, btnPush, btnReport, btnEditList, btnSchedule });

            var filterPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = UiScale.P(16, 10, 16, 10),
                BackColor = Color.FromArgb(241, 245, 249),
                WrapContents = true
            };

            chkOnlyNew = new CheckBox { Text = "仅显示未看新片", Checked = true, AutoSize = true, Margin = UiScale.P(0, 5, 18, 4) };
            chkOnlyNew.CheckedChanged += (s, e) => RefreshGrid();

            chkUpcoming = new CheckBox { Text = "包含即将发售(预约)", Checked = config.includeUpcoming, AutoSize = true, Margin = UiScale.P(0, 5, 22, 4) };
            chkUpcoming.CheckedChanged += (s, e) => { config.includeUpcoming = chkUpcoming.Checked; Program.SaveConfig(config); };

            var lblSearch = new Label { Text = "筛选：", AutoSize = true, Margin = UiScale.P(0, 6, 4, 4) };
            txtFilter = new TextBox { Width = UiScale.S(220), Margin = UiScale.P(0, 2, 16, 2) };
            txtFilter.TextChanged += (s, e) => RefreshGrid();

            var lblTip = new Label { Text = "提示：双击任意行打开 Jable 观看；右键可复制番号或单独标记已看", AutoSize = true, ForeColor = Color.FromArgb(100, 116, 139), Margin = UiScale.P(4, 6, 0, 4) };

            filterPanel.Controls.AddRange(new Control[] { chkOnlyNew, chkUpcoming, lblSearch, txtFilter, lblTip });

            grid = new DataGridView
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
                ColumnHeadersHeight = UiScale.S(44),
                AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = Color.FromArgb(248, 250, 252),
                    Padding = UiScale.P(10, 8, 10, 8)
                }
            };
            grid.RowTemplate.Height = UiScale.S(48);
            grid.DefaultCellStyle = new DataGridViewCellStyle
            {
                Font = new Font("Microsoft YaHei UI", 10f),
                ForeColor = Color.FromArgb(30, 41, 59),
                SelectionBackColor = Color.FromArgb(219, 234, 254),
                SelectionForeColor = Color.FromArgb(15, 23, 42),
                Padding = UiScale.P(10, 8, 10, 8),
                Alignment = DataGridViewContentAlignment.MiddleLeft
            };
            grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                Padding = UiScale.P(10, 6, 10, 6),
                Alignment = DataGridViewContentAlignment.MiddleLeft
            };
            grid.EnableHeadersVisualStyles = false;

            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "NewTag", HeaderText = "状态", FillWeight = 12 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Actress", HeaderText = "女优", FillWeight = 18 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Code", HeaderText = "番号", FillWeight = 13 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ReleaseDate", HeaderText = "发售/状态", FillWeight = 13 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Title", HeaderText = "影片标题", FillWeight = 44 });

            grid.CellDoubleClick += (s, e) =>
            {
                if (e.RowIndex < 0) return;
                var it = grid.Rows[e.RowIndex].Tag as VideoItem;
                if (it != null) OpenUrl(it.JableUrl);
            };

            var ctx = new ContextMenuStrip { Font = new Font("Microsoft YaHei UI", 9.5f) };
            ctx.Items.Add("在浏览器打开 Jable 观看", null, (s, e) => { var it = SelectedItem(); if (it != null) OpenUrl(it.JableUrl); });
            ctx.Items.Add("打开 DMM / AV-Wiki 详情页", null, (s, e) => { var it = SelectedItem(); if (it != null) OpenUrl(it.DetailUrl); });
            ctx.Items.Add("复制番号", null, (s, e) => { var it = SelectedItem(); if (it != null) Clipboard.SetText(it.Code); });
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
            grid.ContextMenuStrip = ctx;

            var bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = UiScale.S(46), BackColor = Color.White, Padding = UiScale.P(14, 9, 14, 9) };
            progressBar = new ProgressBar { Dock = DockStyle.Right, Width = UiScale.S(220), Style = ProgressBarStyle.Continuous };
            lblStatus = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(51, 65, 85) };
            bottomPanel.Controls.Add(lblStatus);
            bottomPanel.Controls.Add(progressBar);

            Controls.Add(grid);
            Controls.Add(filterPanel);
            Controls.Add(topPanel);
            Controls.Add(bottomPanel);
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
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show("无法打开链接：" + ex.Message); }
        }

        void UpdateStatus(string text)
        {
            if (InvokeRequired) { BeginInvoke((Action)(() => lblStatus.Text = text)); return; }
            lblStatus.Text = text;
        }

        async Task RunCheckAsync()
        {
            if (isRunning) return;
            isRunning = true;
            btnCheck.Enabled = false;
            btnMarkSeen.Enabled = false;
            watchlist = Program.LoadWatchlist();
            config = Program.LoadConfig();
            config.includeUpcoming = chkUpcoming.Checked;

            progressBar.Minimum = 0;
            progressBar.Maximum = Math.Max(1, watchlist.top20.Count);
            progressBar.Value = 0;
            UpdateStatus(string.Format("正在并发检索 {0} 位女优新片（DMM 官方目录 + AV-Wiki）...", watchlist.top20.Count));

            var errs = new List<string>();
            try
            {
                allItems = await Task.Run(() => Fetcher.FetchAll(
                    watchlist,
                    config,
                    (done, total, name) =>
                    {
                        BeginInvoke((Action)(() =>
                        {
                            progressBar.Value = Math.Min(done, progressBar.Maximum);
                            lblStatus.Text = string.Format("扫描进度 {0}/{1}：已完成 {2}", done, total, name);
                        }));
                    },
                    msg => { lock (errs) errs.Add(msg); }
                ));

                RefreshGrid();
                int newCount = allItems.Count(x => x.IsNew);
                btnMarkSeen.Enabled = newCount > 0;

                if (allItems.Count > 0)
                {
                    var reportItems = newCount > 0 ? allItems.Where(x => x.IsNew).ToList() : allItems;
                    ReportGenerator.GenerateHtml(reportItems, allItems.Count, Program.ReportPath);
                }

                string msgDone = string.Format("扫描完成：共抓到 {0} 部近期作品，其中未看新片 {1} 部！", allItems.Count, newCount);
                if (allItems.Count == 0 && errs.Count > 0)
                    msgDone += "（网络连接受限，请确认本机已开启可访问 DMM 的系统代理）";
                UpdateStatus(msgDone);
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

        void RefreshGrid()
        {
            grid.Rows.Clear();
            string kw = (txtFilter.Text ?? "").Trim();
            var filtered = allItems.Where(it =>
            {
                if (chkOnlyNew.Checked && !it.IsNew) return false;
                if (kw.Length > 0)
                {
                    return (it.ActressName ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                        || (it.Code ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                        || (it.Title ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0;
                }
                return true;
            }).ToList();

            foreach (var it in filtered)
            {
                string tag = (it.IsNew ? "★新 " : "已看 ") + it.StatusTag;
                int idx = grid.Rows.Add(tag, "#" + it.ActressRank + " " + it.ActressName, it.Code, it.ReleaseDate, it.Title);
                var row = grid.Rows[idx];
                row.Height = UiScale.S(48);
                row.Tag = it;
                if (it.IsNew)
                {
                    row.Cells["NewTag"].Style.ForeColor = Color.FromArgb(22, 163, 74);
                    row.Cells["NewTag"].Style.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
                    row.Cells["Code"].Style.ForeColor = Color.FromArgb(37, 99, 235);
                    row.Cells["Code"].Style.Font = new Font("Consolas", 10.5f, FontStyle.Bold);
                }
                else
                {
                    row.DefaultCellStyle.ForeColor = Color.FromArgb(100, 116, 139);
                }
            }
        }

        void MarkAllNewAsSeen()
        {
            var newItems = allItems.Where(x => x.IsNew).ToList();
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
            UpdateStatus(string.Format("已将 {0} 部新片全部写入 watchlist.json 去重列表。", newItems.Count));
        }

        void OpenHtmlReport()
        {
            var list = chkOnlyNew.Checked ? allItems.Where(x => x.IsNew).ToList() : allItems;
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
                    var toSend = allItems.Where(x => x.IsNew).ToList();
                    if (toSend.Count == 0) toSend = allItems.Take(5).ToList();
                    if (toSend.Count == 0) { MessageBox.Show("请先点击「立即检查新片」再推送。", "提示"); return; }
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
