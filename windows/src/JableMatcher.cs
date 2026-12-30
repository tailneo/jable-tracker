using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace JableTop20Tracker
{
    static class VideoCacheStore
    {
        const int MaxCacheEntries = 2000;
        static readonly TimeSpan TtlMatchedChineseSub = TimeSpan.FromDays(14);
        static readonly TimeSpan TtlMatchedNoSub = TimeSpan.FromDays(3);
        static readonly TimeSpan TtlNotFound = TimeSpan.FromHours(2);

        static readonly object CacheLock = new object();
        static Dictionary<string, VideoCacheEntry> _cache;
        static bool _dirty = false;
        static DateTime _lastSaveUtc = DateTime.MinValue;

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
                _dirty = true;
            }
        }

        public static void Remove(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return;
            lock (CacheLock)
            {
                var map = EnsureLoaded();
                if (map.Remove(code.Trim().ToUpperInvariant())) _dirty = true;
            }
        }

        public static int ClearUnmatched()
        {
            int removed = 0;
            lock (CacheLock)
            {
                var map = EnsureLoaded();
                var keys = map.Where(kv => kv.Value != null && kv.Value.state != "matched").Select(kv => kv.Key).ToList();
                removed = keys.Count;
                foreach (var k in keys) map.Remove(k);
                if (removed > 0) _dirty = true;
            }
            Save();
            return removed;
        }

        public static void ClearNotFound()
        {
            ClearUnmatched();
        }

        public static int ClearAll()
        {
            int count;
            lock (CacheLock)
            {
                var map = EnsureLoaded();
                count = map.Count;
                map.Clear();
                _dirty = true;
            }
            Save();
            return count;
        }

        public static void GetStats(out int totalCount, out int matchedCount, out int unmatchedCount, out long fileSizeBytes)
        {
            lock (CacheLock)
            {
                var map = EnsureLoaded();
                totalCount = map.Count;
                matchedCount = map.Values.Count(v => v != null && v.state == "matched");
                unmatchedCount = totalCount - matchedCount;
            }
            try
            {
                fileSizeBytes = File.Exists(Program.CachePath) ? new FileInfo(Program.CachePath).Length : 0L;
            }
            catch
            {
                fileSizeBytes = 0L;
            }
        }

        public static List<string> GetRecentMatchedCodes(int maxCount)
        {
            lock (CacheLock)
            {
                var map = EnsureLoaded();
                return map.Values
                    .Where(v => v != null && v.state == "matched" && Program.IsSafeHttpUrl(v.jableUrl) && !string.IsNullOrWhiteSpace(v.code) && Fetcher.RxValidVideoCode.IsMatch(v.code))
                    .OrderByDescending(v => ParseCheckedAtUtc(v.checkedAtUtc))
                    .Take(maxCount)
                    .Select(v => v.code.Trim().ToUpperInvariant())
                    .ToList();
            }
        }

        static DateTime ParseCheckedAtUtc(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DateTime.MinValue;
            DateTime dt;
            if (DateTime.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out dt))
            {
                return dt;
            }
            return DateTime.MinValue;
        }

        public static bool IsFreshMatched(VideoCacheEntry e)
        {
            if (e == null || e.state != "matched" || !Program.IsSafeHttpUrl(e.jableUrl)) return false;
            DateTime dt = ParseCheckedAtUtc(e.checkedAtUtc);
            if (dt == DateTime.MinValue) return false;
            TimeSpan ttl = e.hasChineseSub ? TtlMatchedChineseSub : TtlMatchedNoSub;
            return (DateTime.UtcNow - dt) < ttl;
        }

        public static bool IsFreshNotFound(VideoCacheEntry e)
        {
            if (e == null || e.state != "not_found") return false;
            DateTime dt = ParseCheckedAtUtc(e.checkedAtUtc);
            if (dt == DateTime.MinValue) return false;
            return (DateTime.UtcNow - dt) < TtlNotFound;
        }

        public static void SaveIfDue(TimeSpan interval)
        {
            bool shouldSave = false;
            lock (CacheLock)
            {
                if (_dirty && (DateTime.UtcNow - _lastSaveUtc) >= interval)
                    shouldSave = true;
            }
            if (shouldSave) Save();
        }

        public static void Save()
        {
            string jsonToWrite = null;
            lock (CacheLock)
            {
                try
                {
                    var map = EnsureLoaded();
                    if (map.Count > MaxCacheEntries)
                    {
                        var keepKeys = map
                            .OrderByDescending(kv => ParseCheckedAtUtc(kv.Value != null ? kv.Value.checkedAtUtc : null))
                            .Take(MaxCacheEntries)
                            .Select(kv => kv.Key)
                            .ToList();
                        var keepSet = new HashSet<string>(keepKeys, StringComparer.OrdinalIgnoreCase);
                        var evict = map.Keys.Where(k => !keepSet.Contains(k)).ToList();
                        foreach (var k in evict) map.Remove(k);
                    }

                    var ordered = new Dictionary<string, VideoCacheEntry>();
                    foreach (var k in map.Keys.OrderBy(x => x, StringComparer.Ordinal))
                        ordered[k] = map[k];

                    var js = new JavaScriptSerializer { MaxJsonLength = 20 * 1024 * 1024 };
                    jsonToWrite = Storage.FormatJson(js.Serialize(ordered));
                    _dirty = false;
                    _lastSaveUtc = DateTime.UtcNow;
                }
                catch { }
            }

            if (jsonToWrite != null)
            {
                try { Storage.AtomicWriteAllText(Program.CachePath, jsonToWrite); }
                catch { }
            }
        }
    }

    static class JableMatcher
    {
        enum SearchEngineKind { SerperApi, BraveApi, YahooJp, BingRss, BingHtml, DuckDuckGoLite }

        class SearchHit
        {
            public string Url;
            public string RawLink;
            public string Slug;
            public string Title;
            public string Snippet;
            public string ApiDate;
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
            if (k == SearchEngineKind.YahooJp) return "Yahoo Japan";
            if (k == SearchEngineKind.BingRss) return "Bing RSS";
            if (k == SearchEngineKind.BingHtml) return "Bing 网页";
            return "DuckDuckGo Lite";
        }

        static readonly Regex RxAnchorTag = new Regex(@"<a\b([^>]*)>([\s\S]*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxHrefAttr = new Regex(@"\bhref\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxDdgLiteSnippet = new Regex(@"<td\b[^>]*class\s*=\s*[""'][^""']*result-snippet[^""']*[""'][^>]*>([\s\S]*?)</td>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly Regex RxYahooCard = new Regex(@"<div\s+class=""[^""]*sw-CardBase[^""]*""[\s\S]*?(?=<div\s+class=""[^""]*sw-CardBase|<div\s+class=""[^""]*Pagenation|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxYahooH3 = new Regex(@"<h3[^>]*>([\s\S]*?)</h3>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxYahooH2 = new Regex(@"<h2[^>]*>([\s\S]*?)</h2>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxYahooSummary = new Regex(@"<p\s+class=""[^""]*sw-Card__summary[^""]*""[^>]*>([\s\S]*?)</p>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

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

        // Support both canonical /videos/<slug>/ and mirror /s0/videos/<slug>/ (e.g. jable.tv/s0/videos/pred-906/)
        static readonly Regex RxJableVideoUrl = new Regex(@"https?://(?:(?:www|en|jp)\.)?jable\.tv/(?:s\d+/)?videos/([a-z0-9][a-z0-9_-]{2,48})(?:/|\?|\b|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxJableEncodedUrl = new Regex(@"jable\.tv%2[fF](?:s\d+%2[fF])?videos%2[fF]([a-z0-9][a-z0-9_-]{2,48})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxJableBarePath = new Regex(@"jable\.tv\s*(?:/|›|&rsaquo;|>)\s*(?:s\d+\s*(?:/|›|&rsaquo;|>)\s*)?videos\s*(?:/|›|&rsaquo;|>)\s*([a-z0-9][a-z0-9_-]{2,48})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxBingUParam = new Regex(@"[?&]u=(a1[A-Za-z0-9\-_]+)", RegexOptions.Compiled);
        static readonly Regex RxDdgUddg = new Regex(@"[?&]uddg=([^&""']+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly Regex RxCnSubSuffix = new Regex(@"^(?:c\d*|ch|cn|uc)(?:[-_]\d+)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxOtherValidSuffix = new Regex(@"^(?:u|r|hd|4k|v\d+|\d{1,2}|[a-z]{1,2}\d?)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Jable publish time extraction patterns (longer units like 星期/週間/分鐘 placed before shorter ones!)
        static readonly Regex RxRelZhJa = new Regex(@"(?<!\d)(\d{1,3})\s*(分鐘|分钟|分|小時|小时|時間|时间|星期|禮拜|礼拜|週間|周間|週|周|個月|个月|ヶ月|か月|天|日|年)\s*前", RegexOptions.Compiled);
        static readonly Regex RxRelZhJaWithViews = new Regex(@"(?<!\d)(\d{1,3})\s*(分鐘|分钟|分|小時|小时|時間|时间|星期|禮拜|礼拜|週間|周間|週|周|個月|个月|ヶ月|か月|天|日|年)\s*前[\s·•|]+(?:\d{1,3}(?:[\s,]\d{3})+|\d{3,})", RegexOptions.Compiled);
        static readonly Regex RxRelEn = new Regex(@"\b(\d{1,3}|a|an)\s+(minutes?|mins?|hours?|hrs?|days?|weeks?|months?|years?)\s+ago\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxRelEnWithViews = new Regex(@"\b(\d{1,3}|a|an)\s+(minutes?|mins?|hours?|hrs?|days?|weeks?|months?|years?)\s+ago\b[\s·•|]+(?:\d{1,3}(?:[\s,]\d{3})+|\d{3,})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxLabeledIsoDate = new Regex(@"(?:上市[於于]|発売(?:された)?|released?(?:\s+on)?|上傳[於于]|上传[于於])\s*(\d{4})[-/年](\d{1,2})[-/月](\d{1,2})日?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxExplicitIsoDate = new Regex(@"(?:上市[於于]|発売(?:された)?|released?(?:\s+on)?|上傳[於于]|上传[于於])?\s*(\d{4})[-/年](\d{1,2})[-/月](\d{1,2})日?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxJableCommentCut = new Regex(@"(?:Premium\s+Sex|問題回報|問題フィードバック|Report\s+Video|登入後即可留言|ログインした後コメント|Thank\s+you!\s+Your\s+comment|留言\s*\(|コメント\s*\(|載入更多|もっと見る)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static string StripJableCommentTail(string snippet)
        {
            if (string.IsNullOrWhiteSpace(snippet)) return "";
            var m = RxJableCommentCut.Match(snippet);
            return m.Success ? snippet.Substring(0, m.Index).Trim() : snippet.Trim();
        }

        static bool TryParseRelMatchZhJa(Match mZh, out int relDays, out string rawRelLabel)
        {
            relDays = -1;
            rawRelLabel = null;
            if (mZh == null || !mZh.Success) return false;
            int n;
            if (!int.TryParse(mZh.Groups[1].Value, out n) || n < 0) return false;
            string unit = mZh.Groups[2].Value;
            if (unit == "分鐘" || unit == "分钟" || unit == "分") { relDays = 0; rawRelLabel = "刚刚"; }
            else if (unit == "小時" || unit == "小时" || unit == "時間" || unit == "时间") { relDays = 0; rawRelLabel = n + "小时前"; }
            else if (unit == "天" || unit == "日") { relDays = n; rawRelLabel = n + "天前"; }
            else if (unit == "星期" || unit == "禮拜" || unit == "礼拜" || unit == "週間" || unit == "周間" || unit == "週" || unit == "周") { relDays = n * 7; rawRelLabel = n + "周前"; }
            else if (unit == "個月" || unit == "个月" || unit == "ヶ月" || unit == "か月") { relDays = n * 30; rawRelLabel = n + "个月前"; }
            else if (unit == "年") { relDays = n * 365; rawRelLabel = n + "年前"; }
            return relDays >= 0;
        }

        static bool TryParseRelMatchEn(Match mEn, out int relDays, out string rawRelLabel)
        {
            relDays = -1;
            rawRelLabel = null;
            if (mEn == null || !mEn.Success) return false;
            string numTok = mEn.Groups[1].Value.ToLowerInvariant();
            int n = (numTok == "a" || numTok == "an") ? 1 : 0;
            if (n == 0) int.TryParse(numTok, out n);
            string unit = mEn.Groups[2].Value.ToLowerInvariant();
            if (unit.StartsWith("min")) { relDays = 0; rawRelLabel = "刚刚"; }
            else if (unit.StartsWith("hour") || unit.StartsWith("hr")) { relDays = 0; rawRelLabel = n + "小时前"; }
            else if (unit.StartsWith("day")) { relDays = n; rawRelLabel = n + "天前"; }
            else if (unit.StartsWith("week")) { relDays = n * 7; rawRelLabel = n + "周前"; }
            else if (unit.StartsWith("month")) { relDays = n * 30; rawRelLabel = n + "个月前"; }
            else if (unit.StartsWith("year")) { relDays = n * 365; rawRelLabel = n + "年前"; }
            return relDays >= 0;
        }

        public static bool TryExtractJablePublishInfo(
            string snippet,
            string apiDate,
            DateTime checkedAtUtc,
            out string displayText,
            out int ageDays,
            out DateTime estimatedPublishUtc)
        {
            int conf;
            return TryExtractJablePublishInfoWithConfidence(snippet, apiDate, checkedAtUtc, out displayText, out ageDays, out estimatedPublishUtc, out conf);
        }

        public static bool IsExactCalendarDate(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return false;
            return Regex.IsMatch(s.Trim(), @"^\d{4}/\d{2}/\d{2}$");
        }

        // Confidence: 4 = explicit Jable 上市於 / 発売された / Released on YYYY-MM-DD in snippet (highest!);
        //             3 = explicit calendar apiDate (e.g. "2026年12月17日", "Dec 17, 2026");
        //             2 = Jable header relAge+views or pre-comment snippet relAge (fallback for CN-sub updated pages without 上市於);
        //             1 = relative apiDate fallback
        static bool TryExtractJablePublishInfoWithConfidence(
            string snippet,
            string apiDate,
            DateTime checkedAtUtc,
            out string displayText,
            out int ageDays,
            out DateTime estimatedPublishUtc,
            out int confidence)
        {
            displayText = "";
            ageDays = -1;
            estimatedPublishUtc = DateTime.MinValue;
            confidence = 0;

            DateTime refUtc = (checkedAtUtc > new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc))
                ? checkedAtUtc
                : DateTime.UtcNow;
            int cacheDeltaDays = Math.Max(0, (int)(DateTime.UtcNow - refUtc).TotalDays);

            // Level 1 (conf=4): Explicit Jable 上市於 / 発売された / Released on YYYY-MM-DD date in snippet
            if (!string.IsNullOrWhiteSpace(snippet))
            {
                var lm = RxLabeledIsoDate.Match(snippet);
                if (lm.Success)
                {
                    DateTime ldt;
                    if (TryBuildDate(lm.Groups[1].Value, lm.Groups[2].Value, lm.Groups[3].Value, out ldt))
                    {
                        estimatedPublishUtc = DateTime.SpecifyKind(ldt.Date, DateTimeKind.Utc);
                        ageDays = Math.Max(0, (int)(DateTime.UtcNow.Date - ldt.Date).TotalDays);
                        displayText = ldt.ToString("yyyy/MM/dd");
                        confidence = 4;
                        return true;
                    }
                }
            }

            // Level 2 (conf=3): Explicit calendar apiDate (e.g. "2026年12月17日" / "Dec 17, 2026" — NOT relative "5 天前" comment recrawls!)
            if (!string.IsNullOrWhiteSpace(apiDate))
            {
                DateTime apiDt;
                if (TryParseExplicitDate(apiDate, out apiDt))
                {
                    estimatedPublishUtc = DateTime.SpecifyKind(apiDt.Date, DateTimeKind.Utc);
                    ageDays = Math.Max(0, (int)(DateTime.UtcNow.Date - apiDt.Date).TotalDays);
                    displayText = apiDt.ToString("yyyy/MM/dd");
                    confidence = 3;
                    return true;
                }
            }

            string preComment = StripJableCommentTail(snippet);

            // Level 3 (conf=2): Fallback to Jable video header relative time (for CN-sub updated pages where 上市於 is replaced)
            int relDays = -1;
            string rawRelLabel = null;
            if (!string.IsNullOrEmpty(preComment))
            {
                if (TryParseRelMatchZhJa(RxRelZhJaWithViews.Match(preComment), out relDays, out rawRelLabel)
                    || TryParseRelMatchEn(RxRelEnWithViews.Match(preComment), out relDays, out rawRelLabel)
                    || TryParseRelMatchZhJa(RxRelZhJa.Match(preComment), out relDays, out rawRelLabel)
                    || TryParseRelMatchEn(RxRelEn.Match(preComment), out relDays, out rawRelLabel))
                {
                    estimatedPublishUtc = refUtc.AddDays(-relDays);
                    ageDays = relDays + cacheDeltaDays;
                    displayText = cacheDeltaDays >= 2 ? FormatAgeDaysLabel(ageDays) : rawRelLabel;
                    confidence = 2;
                    return true;
                }
                if (preComment.IndexOf("yesterday", StringComparison.OrdinalIgnoreCase) >= 0 || preComment.IndexOf("昨天", StringComparison.Ordinal) >= 0)
                {
                    estimatedPublishUtc = refUtc.AddDays(-1);
                    ageDays = 1 + cacheDeltaDays;
                    displayText = cacheDeltaDays >= 2 ? FormatAgeDaysLabel(ageDays) : "1天前";
                    confidence = 2;
                    return true;
                }
                DateTime preDt;
                if (TryParseExplicitDate(preComment, out preDt))
                {
                    estimatedPublishUtc = DateTime.SpecifyKind(preDt.Date, DateTimeKind.Utc);
                    ageDays = Math.Max(0, (int)(DateTime.UtcNow.Date - preDt.Date).TotalDays);
                    displayText = preDt.ToString("yyyy/MM/dd");
                    confidence = 2;
                    return true;
                }
            }

            // Level 4 (conf=1): Relative apiDate lowest fallback
            if (!string.IsNullOrWhiteSpace(apiDate))
            {
                if (TryParseRelMatchZhJa(RxRelZhJa.Match(apiDate), out relDays, out rawRelLabel)
                    || TryParseRelMatchEn(RxRelEn.Match(apiDate), out relDays, out rawRelLabel))
                {
                    estimatedPublishUtc = refUtc.AddDays(-relDays);
                    ageDays = relDays + cacheDeltaDays;
                    displayText = cacheDeltaDays >= 2 ? FormatAgeDaysLabel(ageDays) : rawRelLabel;
                    confidence = 1;
                    return true;
                }
                if (apiDate.IndexOf("yesterday", StringComparison.OrdinalIgnoreCase) >= 0 || apiDate.IndexOf("昨天", StringComparison.Ordinal) >= 0)
                {
                    estimatedPublishUtc = refUtc.AddDays(-1);
                    ageDays = 1 + cacheDeltaDays;
                    displayText = cacheDeltaDays >= 2 ? FormatAgeDaysLabel(ageDays) : "1天前";
                    confidence = 1;
                    return true;
                }
            }

            return false;
        }

        static bool TryBuildDate(string ys, string ms, string ds, out DateTime dt)
        {
            dt = DateTime.MinValue;
            int y, mo, d;
            if (int.TryParse(ys, out y) && int.TryParse(ms, out mo) && int.TryParse(ds, out d)
                && y >= 2015 && y <= DateTime.UtcNow.Year + 2
                && mo >= 1 && mo <= 12 && d >= 1 && d <= 31)
            {
                try { dt = new DateTime(y, mo, d); return true; }
                catch { }
            }
            return false;
        }

        static bool TryParseExplicitDate(string text, out DateTime dt)
        {
            dt = DateTime.MinValue;
            if (string.IsNullOrWhiteSpace(text)) return false;

            var m = RxExplicitIsoDate.Match(text);
            if (m.Success)
            {
                int y, mo, d;
                if (int.TryParse(m.Groups[1].Value, out y)
                    && int.TryParse(m.Groups[2].Value, out mo)
                    && int.TryParse(m.Groups[3].Value, out d)
                    && y >= 2015 && y <= DateTime.UtcNow.Year + 2
                    && mo >= 1 && mo <= 12 && d >= 1 && d <= 31)
                {
                    try
                    {
                        dt = new DateTime(y, mo, d);
                        return true;
                    }
                    catch { }
                }
            }

            DateTime parsed;
            if (DateTime.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out parsed)
                && parsed.Year >= 2015 && parsed.Year <= DateTime.UtcNow.Year + 2)
            {
                dt = parsed;
                return true;
            }
            return false;
        }

        public static string FormatAgeDaysLabel(int days)
        {
            if (days <= 0) return "今天";
            if (days < 7) return days + "天前";
            if (days < 30) return (days / 7) + "周前";
            if (days < 365) return Math.Max(1, days / 30) + "个月前";
            return Math.Max(1, days / 365) + "年前";
        }

        public static int GetEffectiveAgeDays(VideoItem it)
        {
            if (it == null) return -1;
            if (it.JableAgeDays >= 0) return it.JableAgeDays;
            if (!string.IsNullOrWhiteSpace(it.ReleaseDate))
            {
                DateTime rel;
                if (DateTime.TryParseExact(it.ReleaseDate.Trim(), "yyyy/MM/dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out rel))
                {
                    return (int)(DateTime.Today - rel.Date).TotalDays;
                }
            }
            return -1;
        }

        public static bool IsWithinMaxAge(VideoItem it, int maxAgeDays)
        {
            if (it == null || maxAgeDays <= 0) return true;
            int age = GetEffectiveAgeDays(it);
            if (age < 0) return true; // Future pre-orders or unknown date: keep
            return age <= maxAgeDays;
        }

        public static int GetJableRecencySortKey(VideoItem it)
        {
            if (it == null) return 0;
            if (it.JableAgeDays >= 0)
            {
                // Higher = newer; known Jable publish times stay cleanly ahead of unknown dates
                return 200000000 - Math.Min(10000000, it.JableAgeDays);
            }
            int dmmKey = Fetcher.GetReleaseDateSortKey(it.ReleaseDate);
            if (dmmKey > 0) return 100000000 + dmmKey;
            return it.JableMatched ? 50000000 : 0;
        }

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

        static List<string> ExtractAllJableSlugs(string text)
        {
            var slugs = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return slugs;

            string unescapedHtml = WebUtility.HtmlDecode(text);
            var scanTargets = new List<string> { unescapedHtml };

            // Decode ALL embedded Bing u=a1... Base64 redirect parameters (not just the first!)
            foreach (Match mU in RxBingUParam.Matches(unescapedHtml))
            {
                try
                {
                    string b64 = mU.Groups[1].Value.Substring(2).Replace('-', '+').Replace('_', '/');
                    int mod = b64.Length % 4;
                    if (mod > 0) b64 += new string('=', 4 - mod);
                    string dec = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                    if (Program.IsSafeHttpUrl(dec)) scanTargets.Add(dec);
                }
                catch { }
            }

            // Decode ALL embedded DDG uddg=... redirect parameters
            foreach (Match mDdg in RxDdgUddg.Matches(unescapedHtml))
            {
                try
                {
                    string dec = Uri.UnescapeDataString(mDdg.Groups[1].Value);
                    if (Program.IsSafeHttpUrl(dec)) scanTargets.Add(dec);
                }
                catch { }
            }

            foreach (string target in scanTargets)
            {
                foreach (Match m in RxJableVideoUrl.Matches(target))
                {
                    string sl = m.Groups[1].Value.Trim().TrimEnd('-', '_').ToLowerInvariant();
                    if (!string.IsNullOrEmpty(sl) && !slugs.Contains(sl)) slugs.Add(sl);
                }
                foreach (Match m in RxJableEncodedUrl.Matches(target))
                {
                    string sl = m.Groups[1].Value.Trim();
                    try { sl = Uri.UnescapeDataString(sl); } catch { }
                    sl = sl.Trim().TrimEnd('-', '_').ToLowerInvariant();
                    if (!string.IsNullOrEmpty(sl) && !slugs.Contains(sl)) slugs.Add(sl);
                }
                foreach (Match m in RxJableBarePath.Matches(target))
                {
                    string sl = m.Groups[1].Value.Trim().TrimEnd('-', '_').ToLowerInvariant();
                    if (!string.IsNullOrEmpty(sl) && !slugs.Contains(sl)) slugs.Add(sl);
                }
            }
            return slugs;
        }

        static string ExtractJableSlug(string text)
        {
            var list = ExtractAllJableSlugs(text);
            return list.Count > 0 ? list[0] : null;
        }

        static string CleanJableTitle(string rawTitle, string code)
        {
            string t = Fetcher.CleanText(rawTitle);
            if (string.IsNullOrEmpty(t)) return "";
            t = Regex.Replace(t, @"\s*[-|–—]\s*Jable\.TV.*$", "", RegexOptions.IgnoreCase).Trim();
            t = Regex.Replace(t, @"\s*Jable\.TV.*$", "", RegexOptions.IgnoreCase).Trim();
            if (!string.IsNullOrEmpty(code))
            {
                t = Regex.Replace(t, @"^\s*" + Regex.Escape(code) + @"(?:[-_][a-z0-9]+)?[\s:：\-–—]*", "", RegexOptions.IgnoreCase).Trim();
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

        static List<SearchHit> ParseYahooJpHtml(string html, out int rawItemCount)
        {
            var hits = new List<SearchHit>();
            rawItemCount = 0;
            if (string.IsNullOrEmpty(html)) return hits;

            var seenSlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Match cm in RxYahooCard.Matches(html))
            {
                rawItemCount++;
                string card = cm.Value;
                var slugs = ExtractAllJableSlugs(card);
                if (slugs.Count == 0) continue;

                string title = "";
                var h3m = RxYahooH3.Match(card);
                if (h3m.Success) title = Fetcher.CleanText(h3m.Groups[1].Value);
                else
                {
                    var h2m = RxYahooH2.Match(card);
                    if (h2m.Success) title = Fetcher.CleanText(h2m.Groups[1].Value);
                }

                string snip = "";
                var sm = RxYahooSummary.Match(card);
                if (sm.Success) snip = CleanJableSnippet(sm.Groups[1].Value);
                else
                {
                    var pm = RxBingP.Match(card);
                    if (pm.Success) snip = CleanJableSnippet(pm.Groups[1].Value);
                }

                foreach (var slug in slugs)
                {
                    if (seenSlugs.Add(slug))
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
            }

            // Fallback scan across full HTML in case Yahoo JP adjusts card container classes
            foreach (var slug in ExtractAllJableSlugs(html))
            {
                if (seenSlugs.Add(slug))
                {
                    hits.Add(new SearchHit
                    {
                        Slug = slug,
                        Url = "https://jable.tv/videos/" + slug + "/",
                        Title = "",
                        Snippet = ""
                    });
                }
            }

            return hits;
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

            var seenSlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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
                if (!string.IsNullOrEmpty(slug) && seenSlugs.Add(slug))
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

            // Full-page fallback scan (handles nested <li> inside b_algo or Bing markup changes)
            foreach (var slug in ExtractAllJableSlugs(html))
            {
                if (seenSlugs.Add(slug))
                {
                    hits.Add(new SearchHit
                    {
                        Slug = slug,
                        Url = "https://jable.tv/videos/" + slug + "/",
                        Title = "",
                        Snippet = ""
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

        static List<SearchHit> QuerySerperApi(string apiKey, string query, int timeoutMs, CancellationToken ct, out bool ok, out int rawCnt, out int statusCode, out string errMsg)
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
                HttpHelper.ApplyNetworkTuning(req);
                req.Method = "POST";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.KeepAlive = true;
                req.ContentType = "application/json; charset=utf-8";
                req.Headers.Add("X-API-KEY", (apiKey ?? "").Trim());
                byte[] bytes = Encoding.UTF8.GetBytes(payload);
                req.ContentLength = bytes.Length;

                using (ct.Register(() => { try { req.Abort(); } catch { } }))
                {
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
                                    string apiDate = obj.ContainsKey("date") ? Convert.ToString(obj["date"]) : "";
                                    string slug = ExtractJableSlug(link) ?? ExtractJableSlug(snip);
                                    if (!string.IsNullOrEmpty(slug))
                                    {
                                        hits.Add(new SearchHit
                                        {
                                            Slug = slug,
                                            Url = "https://jable.tv/videos/" + slug + "/",
                                            RawLink = link,
                                            Title = Fetcher.CleanText(title),
                                            Snippet = CleanJableSnippet(snip),
                                            ApiDate = apiDate
                                        });
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch (WebException wex)
            {
                using (var r = wex.Response as HttpWebResponse)
                {
                    if (r != null) statusCode = (int)r.StatusCode;
                }
                errMsg = statusCode > 0 ? ("HTTP " + statusCode + " (" + wex.Message + ")") : wex.Message;
            }
            catch (Exception ex)
            {
                errMsg = ex.Message;
            }
            return hits;
        }

        static List<SearchHit> QueryBraveApi(string apiKey, string query, int timeoutMs, CancellationToken ct, out bool ok, out int rawCnt, out int statusCode, out string errMsg)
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
                HttpHelper.ApplyNetworkTuning(req);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.KeepAlive = true;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.Accept = "application/json";
                req.Headers.Add("X-Subscription-Token", (apiKey ?? "").Trim());

                using (ct.Register(() => { try { req.Abort(); } catch { } }))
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
                                string apiDate = obj.ContainsKey("page_age") ? Convert.ToString(obj["page_age"])
                                    : (obj.ContainsKey("age") ? Convert.ToString(obj["age"]) : "");
                                string slug = ExtractJableSlug(link) ?? ExtractJableSlug(snip);
                                if (!string.IsNullOrEmpty(slug))
                                {
                                    hits.Add(new SearchHit
                                    {
                                        Slug = slug,
                                        Url = "https://jable.tv/videos/" + slug + "/",
                                        RawLink = link,
                                        Title = Fetcher.CleanText(title),
                                        Snippet = CleanJableSnippet(snip),
                                        ApiDate = apiDate
                                    });
                                }
                            }
                        }
                    }
                }
            }
            catch (WebException wex)
            {
                using (var r = wex.Response as HttpWebResponse)
                {
                    if (r != null) statusCode = (int)r.StatusCode;
                }
                errMsg = statusCode > 0 ? ("HTTP " + statusCode + " (" + wex.Message + ")") : wex.Message;
            }
            catch (Exception ex)
            {
                errMsg = ex.Message;
            }
            return hits;
        }

        static List<SearchHit> QuerySingleEngine(
            SearchEngineKind engine,
            PushConfig cfg,
            string query,
            int timeoutMs,
            CancellationToken ct,
            out bool engineOk,
            out int rawCnt,
            out int statusCode,
            out string finalHost,
            out string errMsg,
            Action<string> log)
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
                var res = QuerySerperApi(cfg != null ? (cfg.searchApiKey ?? "") : "", query, timeoutMs, ct, out engineOk, out rawCnt, out statusCode, out errMsg);
                if (!engineOk && !string.IsNullOrEmpty(errMsg) && log != null) log("Serper API 错误: " + errMsg);
                return res;
            }
            if (engine == SearchEngineKind.BraveApi)
            {
                finalHost = "api.search.brave.com";
                var res = QueryBraveApi(cfg != null ? (cfg.searchApiKey ?? "") : "", query, timeoutMs, ct, out engineOk, out rawCnt, out statusCode, out errMsg);
                if (!engineOk && !string.IsNullOrEmpty(errMsg) && log != null) log("Brave API 错误: " + errMsg);
                return res;
            }

            try
            {
                if (engine == SearchEngineKind.YahooJp)
                {
                    string html = HttpHelper.GetWithMeta(
                        "https://search.yahoo.co.jp/search?p=" + encQ,
                        "",
                        timeoutMs,
                        ct,
                        out finalHost,
                        out statusCode,
                        "ja-JP,ja;q=0.9,zh-CN;q=0.8,en;q=0.7",
                        null,
                        0);
                    if (!string.IsNullOrEmpty(html) && html.IndexOf("yahoo", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        engineOk = true;
                        return ParseYahooJpHtml(html, out rawCnt);
                    }
                    errMsg = "非 Yahoo Japan 页面";
                }
                else if (engine == SearchEngineKind.BingRss)
                {
                    string bingCookie = "SRCHHPGUSR=SRCHLANG=en&ADLT=OFF&NRSLT=20; _EDGE_S=mkt=en-us&F=1";
                    string xml = HttpHelper.GetWithMeta(
                        "https://www.bing.com/search?format=rss&adlt=off&mkt=en-US&ensearch=1&cc=US&setlang=en&q=" + encQ,
                        bingCookie,
                        timeoutMs,
                        ct,
                        out finalHost,
                        out statusCode,
                        "en-US,en;q=0.9",
                        null,
                        0);
                    bool isCn = !string.IsNullOrEmpty(finalHost) && finalHost.StartsWith("cn.", StringComparison.OrdinalIgnoreCase);
                    if (!isCn && !string.IsNullOrEmpty(xml) && xml.IndexOf("<channel", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var parsed = ParseBingRss(xml, out rawCnt);
                        engineOk = true;
                        return parsed;
                    }
                    // Fallback to global.bing.com when www.bing.com redirects to cn.bing.com
                    if (isCn && !ct.IsCancellationRequested)
                    {
                        string gHost;
                        int gSc;
                        string gXml = HttpHelper.GetWithMeta(
                            "https://global.bing.com/search?format=rss&adlt=off&mkt=en-US&ensearch=1&cc=US&setlang=en&q=" + encQ,
                            bingCookie,
                            timeoutMs,
                            ct,
                            out gHost,
                            out gSc,
                            "en-US,en;q=0.9",
                            null,
                            0);
                        if (!string.IsNullOrEmpty(gXml) && gXml.IndexOf("<channel", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            int gRaw;
                            var gHits = ParseBingRss(gXml, out gRaw);
                            if (gHits.Count > 0)
                            {
                                finalHost = gHost;
                                statusCode = gSc;
                                rawCnt = gRaw;
                                engineOk = true;
                                return gHits;
                            }
                        }
                        errMsg = "代理将 bing.com 分流直连至国内版 cn.bing.com（屏蔽成人域）";
                    }
                    else
                    {
                        errMsg = "非 RSS 响应";
                    }
                }
                else if (engine == SearchEngineKind.BingHtml)
                {
                    string bingCookie = "SRCHHPGUSR=SRCHLANG=en&ADLT=OFF&NRSLT=20; _EDGE_S=mkt=en-us&F=1";
                    string html = HttpHelper.GetWithMeta(
                        "https://www.bing.com/search?adlt=off&mkt=en-US&ensearch=1&cc=US&setlang=en&q=" + encQ,
                        bingCookie,
                        timeoutMs,
                        ct,
                        out finalHost,
                        out statusCode,
                        "en-US,en;q=0.9",
                        null,
                        0);
                    bool isCn = (!string.IsNullOrEmpty(finalHost) && finalHost.StartsWith("cn.", StringComparison.OrdinalIgnoreCase))
                        || (!string.IsNullOrEmpty(html) && html.IndexOf("beian.miit.gov.cn", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!isCn && !string.IsNullOrEmpty(html) && html.IndexOf("bing", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var parsed = ParseBingHtml(html, out rawCnt);
                        engineOk = true;
                        return parsed;
                    }
                    // Fallback to global.bing.com when www.bing.com redirects to cn.bing.com
                    if (isCn && !ct.IsCancellationRequested)
                    {
                        string gHost;
                        int gSc;
                        string gHtml = HttpHelper.GetWithMeta(
                            "https://global.bing.com/search?adlt=off&mkt=en-US&ensearch=1&cc=US&setlang=en&q=" + encQ,
                            bingCookie,
                            timeoutMs,
                            ct,
                            out gHost,
                            out gSc,
                            "en-US,en;q=0.9",
                            null,
                            0);
                        if (!string.IsNullOrEmpty(gHtml) && gHtml.IndexOf("bing", StringComparison.OrdinalIgnoreCase) >= 0
                            && gHtml.IndexOf("beian.miit.gov.cn", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            int gRaw;
                            var gHits = ParseBingHtml(gHtml, out gRaw);
                            if (gHits.Count > 0)
                            {
                                finalHost = gHost;
                                statusCode = gSc;
                                rawCnt = gRaw;
                                engineOk = true;
                                return gHits;
                            }
                        }
                        errMsg = "代理将 bing.com 分流直连至国内版 cn.bing.com（屏蔽成人域）";
                    }
                    else
                    {
                        errMsg = "非 Bing 页面";
                    }
                }
                else
                {
                    string html = HttpHelper.PostFormWithMeta(
                        "https://lite.duckduckgo.com/lite/",
                        "q=" + encQ + "&kp=-2",
                        "",
                        timeoutMs,
                        ct,
                        out finalHost,
                        out statusCode,
                        0);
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
            catch (OperationCanceledException)
            {
                errMsg = "已取消";
            }
            catch (WebException wex)
            {
                using (var r = wex.Response as HttpWebResponse)
                {
                    if (r != null)
                    {
                        statusCode = (int)r.StatusCode;
                        finalHost = r.ResponseUri != null ? r.ResponseUri.Host : "";
                    }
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

        static string BuildProbeQuery()
        {
            var sampleCodes = VideoCacheStore.GetRecentMatchedCodes(3);
            if (sampleCodes.Count == 0)
            {
                sampleCodes = new List<string> { "SSIS-001", "SONE-001", "IPZZ-001" };
            }
            return "site:jable.tv (" + string.Join(" OR ", sampleCodes.Select(c => "\"" + c + "\"")) + ")";
        }

        static List<SearchEngineKind> ProbeHealthyFreeEngines(PushConfig cfg, CancellationToken ct, out bool bingToCn, out string diagnosticText, Action<string> log)
        {
            bingToCn = false;
            var candidateKinds = new List<SearchEngineKind>
            {
                SearchEngineKind.YahooJp,
                SearchEngineKind.BingRss,
                SearchEngineKind.BingHtml,
                SearchEngineKind.DuckDuckGoLite
            };

            string probeQ = BuildProbeQuery();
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
                    var hits = QuerySingleEngine(kind, cfg, probeQ, 6500, ct, out ok, out rawCnt, out sc, out host, out err, log);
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
            try { Storage.AtomicWriteAllText(Program.ProbeLogPath, diagnosticText); } catch { }

            // Prefer Yahoo Japan (Google index) when healthy, then fastest healthy free engine
            return results
                .Where(r => r != null && r.ReturnedJableHits)
                .OrderBy(r => r.Kind == SearchEngineKind.YahooJp ? 0 : 1)
                .ThenBy(r => r.ElapsedMs)
                .Select(r => r.Kind)
                .ToList();
        }

        static List<SearchHit> QueryWithHealthyEngines(
            List<SearchEngineKind> engines,
            PushConfig cfg,
            string query,
            CancellationToken ct,
            out bool anyEngineSucceeded,
            out int maxRawCount,
            out string lastError,
            Action<string> log)
        {
            anyEngineSucceeded = false;
            maxRawCount = 0;
            lastError = "";
            if (engines == null || engines.Count == 0) return new List<SearchHit>();

            foreach (var eng in engines)
            {
                if (ct.IsCancellationRequested) break;
                bool ok;
                int rawCnt, sc;
                string host, err;
                var hits = QuerySingleEngine(eng, cfg, query, 6500, ct, out ok, out rawCnt, out sc, out host, out err, log);
                if (ok)
                {
                    anyEngineSucceeded = true;
                    maxRawCount = rawCnt;
                    return hits;
                }
                if (!string.IsNullOrEmpty(err))
                    lastError = EngineDisplayName(eng) + ": " + err;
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
                    if (VideoCacheStore.IsFreshMatched(cached) || VideoCacheStore.IsFreshNotFound(cached))
                    {
                        ApplyCacheToItem(it, cached);
                    }
                    else
                    {
                        // Preserve any previously translated text & matched URL while keeping verification pending for recheck
                        PreserveCachedMetadata(it, cached);
                    }
                }
            }
        }

        static void PreserveCachedMetadata(VideoItem item, VideoCacheEntry entry)
        {
            if (item == null || entry == null) return;
            if (!string.IsNullOrWhiteSpace(entry.jableTitle) && string.IsNullOrWhiteSpace(item.JableTitle)) item.JableTitle = entry.jableTitle;
            if (!string.IsNullOrWhiteSpace(entry.jableSnippet) && string.IsNullOrWhiteSpace(item.JableSnippet)) item.JableSnippet = entry.jableSnippet;
            if (!string.IsNullOrWhiteSpace(entry.introJp) && string.IsNullOrWhiteSpace(item.IntroJp)) item.IntroJp = entry.introJp;
            if (!string.IsNullOrWhiteSpace(entry.studio) && string.IsNullOrWhiteSpace(item.Studio)) item.Studio = entry.studio;
            if (!string.IsNullOrWhiteSpace(entry.duration) && string.IsNullOrWhiteSpace(item.Duration)) item.Duration = entry.duration;
            if (!string.IsNullOrWhiteSpace(entry.titleZh) && string.IsNullOrWhiteSpace(item.TitleZh)) item.TitleZh = entry.titleZh;
            if (!string.IsNullOrWhiteSpace(entry.introZh) && string.IsNullOrWhiteSpace(item.IntroZh)) item.IntroZh = entry.introZh;
        }

        static int EvaluateSlugScore(string slugLower, string codeLower, out bool isSubbedSlug)
        {
            isSubbedSlug = false;
            if (string.IsNullOrEmpty(slugLower) || string.IsNullOrEmpty(codeLower)) return -1;
            if (slugLower == codeLower) return 20;

            string suffix = null;
            if (slugLower.StartsWith(codeLower + "-", StringComparison.Ordinal))
                suffix = slugLower.Substring(codeLower.Length + 1);
            else if (slugLower.StartsWith(codeLower + "_", StringComparison.Ordinal))
                suffix = slugLower.Substring(codeLower.Length + 1);

            if (string.IsNullOrEmpty(suffix)) return -1;

            if (RxCnSubSuffix.IsMatch(suffix))
            {
                isSubbedSlug = true;
                return 30;
            }
            if (RxOtherValidSuffix.IsMatch(suffix))
            {
                return 12;
            }
            return -1;
        }

        static bool ContainsChineseSubHint(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return text.IndexOf("中文字幕", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("中国語字幕", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("中國語字幕", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("中字", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static SearchHit FindBestMatchForCode(List<SearchHit> hits, string code)
        {
            if (hits == null || hits.Count == 0 || string.IsNullOrWhiteSpace(code)) return null;
            string codeLower = code.Trim().ToLowerInvariant();
            SearchHit best = null;
            int bestScore = -1;

            // Track highest-confidence publish info across ALL matching hits (e.g. combining -c URL with ?lang=jp header snippet)
            string mergedDateSnippet = null;
            string mergedApiDate = null;
            int mergedPubConf = 0;

            foreach (var h in hits)
            {
                if (h == null || string.IsNullOrEmpty(h.Slug)) continue;
                bool isSubSlug;
                int score = EvaluateSlugScore(h.Slug.ToLowerInvariant(), codeLower, out isSubSlug);
                if (score <= 0) continue;

                string tmpTxt;
                int tmpAge;
                DateTime tmpUtc;
                int tmpConf;
                bool hasPub = TryExtractJablePublishInfoWithConfidence(h.Snippet, h.ApiDate, DateTime.UtcNow, out tmpTxt, out tmpAge, out tmpUtc, out tmpConf);
                if (hasPub && tmpConf > mergedPubConf)
                {
                    mergedPubConf = tmpConf;
                    mergedDateSnippet = h.Snippet;
                    mergedApiDate = h.ApiDate;
                }

                if (!isSubSlug && (ContainsChineseSubHint(h.Title) || ContainsChineseSubHint(h.Snippet)))
                    score += 8;
                if (!string.IsNullOrEmpty(h.Title)) score += 2;
                if (!string.IsNullOrEmpty(h.Snippet)) score += 1;
                if (hasPub) score += (tmpConf >= 3 ? 4 : (tmpConf == 2 ? 3 : 1));
                // Prefer Chinese/default jable.tv pages over en.jable.tv / ?lang=en
                string rl = h.RawLink ?? "";
                bool isEnglishPage = rl.IndexOf("en.jable.tv", StringComparison.OrdinalIgnoreCase) >= 0
                    || rl.IndexOf("lang=en", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!isEnglishPage) score += 2;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = h;
                }
            }

            if (best != null && mergedPubConf > 0)
            {
                string bestTxt;
                int bestAge;
                DateTime bestUtc;
                int bestConf;
                TryExtractJablePublishInfoWithConfidence(best.Snippet, best.ApiDate, DateTime.UtcNow, out bestTxt, out bestAge, out bestUtc, out bestConf);
                if (bestConf < mergedPubConf)
                {
                    best = new SearchHit
                    {
                        Url = best.Url,
                        RawLink = best.RawLink,
                        Slug = best.Slug,
                        Title = best.Title,
                        Snippet = !string.IsNullOrWhiteSpace(mergedDateSnippet) ? mergedDateSnippet : best.Snippet,
                        ApiDate = !string.IsNullOrWhiteSpace(mergedApiDate) ? mergedApiDate : best.ApiDate
                    };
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

                DateTime checkedUtc = DateTime.UtcNow;
                DateTime parsedChecked;
                if (!string.IsNullOrWhiteSpace(entry.checkedAtUtc)
                    && DateTime.TryParse(entry.checkedAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out parsedChecked))
                {
                    checkedUtc = parsedChecked;
                }

                // Seamless upgrade: if cached snippet already contains exact 上市於/発売された YYYY-MM-DD, prefer it over relative "X个月前"!
                bool upgradedFromSnippet = false;
                if (!IsExactCalendarDate(entry.jablePublishedText) && !string.IsNullOrWhiteSpace(entry.jableSnippet))
                {
                    var lm = RxLabeledIsoDate.Match(entry.jableSnippet);
                    DateTime ldt;
                    if (lm.Success && TryBuildDate(lm.Groups[1].Value, lm.Groups[2].Value, lm.Groups[3].Value, out ldt))
                    {
                        string exactStr = ldt.ToString("yyyy/MM/dd");
                        int exactDays = Math.Max(0, (int)(DateTime.UtcNow.Date - ldt.Date).TotalDays);
                        item.JablePublishedText = exactStr;
                        item.JableAgeDays = exactDays;
                        entry.jablePublishedText = exactStr;
                        entry.jablePublishedUtc = DateTime.SpecifyKind(ldt.Date, DateTimeKind.Utc).ToString("o");
                        entry.listingDateChecked = true;
                        entry.listingDateVer = 2;
                        VideoCacheStore.Set(item.Code, entry);
                        upgradedFromSnippet = true;
                    }
                }

                // Prefer stored jablePublishedUtc/Text; fallback to parsing cached jableSnippet (seamless upgrade for old caches!)
                DateTime storedPubUtc;
                if (!upgradedFromSnippet
                    && !string.IsNullOrWhiteSpace(entry.jablePublishedUtc)
                    && DateTime.TryParse(entry.jablePublishedUtc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out storedPubUtc)
                    && storedPubUtc.Year >= 2015)
                {
                    int effDays = Math.Max(0, (int)(DateTime.UtcNow - storedPubUtc).TotalDays);
                    item.JableAgeDays = effDays;
                    int deltaSinceCheck = Math.Max(0, (int)(DateTime.UtcNow - checkedUtc).TotalDays);
                    if (!string.IsNullOrWhiteSpace(entry.jablePublishedText) && (deltaSinceCheck < 2 || entry.jablePublishedText.Contains("/")))
                        item.JablePublishedText = entry.jablePublishedText;
                    else
                        item.JablePublishedText = FormatAgeDaysLabel(effDays);
                }
                else if (!upgradedFromSnippet)
                {
                    string pubTxt;
                    int pubDays;
                    DateTime pubUtc;
                    if (TryExtractJablePublishInfo(entry.jableSnippet, entry.jablePublishedText, checkedUtc, out pubTxt, out pubDays, out pubUtc))
                    {
                        item.JablePublishedText = pubTxt;
                        item.JableAgeDays = pubDays;
                    }
                    else if (!string.IsNullOrWhiteSpace(entry.jablePublishedText))
                    {
                        item.JablePublishedText = entry.jablePublishedText;
                    }
                }
            }
            PreserveCachedMetadata(item, entry);
        }

        static void ApplyMatchHit(VideoItem item, SearchHit best)
        {
            string cleanTitle = CleanJableTitle(best.Title, item.Code);
            bool isSubSlug;
            EvaluateSlugScore(best.Slug.ToLowerInvariant(), (item.Code ?? "").Trim().ToLowerInvariant(), out isSubSlug);
            bool hasCnSub = isSubSlug
                || ContainsChineseSubHint(best.Title)
                || ContainsChineseSubHint(best.Snippet);

            string pubTxt;
            int pubDays;
            DateTime pubUtc;
            bool hasPub = TryExtractJablePublishInfo(best.Snippet, best.ApiDate, DateTime.UtcNow, out pubTxt, out pubDays, out pubUtc);

            var existing = VideoCacheStore.Get(item.Code) ?? new VideoCacheEntry { code = item.Code };

            // Never downgrade an existing exact 上市於 YYYY/MM/DD date to a relative label
            if (IsExactCalendarDate(existing.jablePublishedText) && !IsExactCalendarDate(pubTxt))
            {
                DateTime prevDt;
                if (TryParseExplicitDate(existing.jablePublishedText, out prevDt))
                {
                    pubTxt = prevDt.ToString("yyyy/MM/dd");
                    pubUtc = DateTime.SpecifyKind(prevDt.Date, DateTimeKind.Utc);
                    pubDays = Math.Max(0, (int)(DateTime.UtcNow.Date - prevDt.Date).TotalDays);
                    hasPub = true;
                }
            }

            item.JableMatched = true;
            item.JableMatchState = "matched";
            item.MatchedJableUrl = best.Url;
            item.HasChineseSub = hasCnSub;
            if (!string.IsNullOrWhiteSpace(cleanTitle)) item.JableTitle = cleanTitle;
            if (!string.IsNullOrWhiteSpace(best.Snippet)) item.JableSnippet = best.Snippet;
            if (hasPub)
            {
                item.JablePublishedText = pubTxt;
                item.JableAgeDays = pubDays;
            }

            existing.state = "matched";
            existing.jableUrl = best.Url;
            existing.hasChineseSub = hasCnSub;
            if (!string.IsNullOrWhiteSpace(cleanTitle)) existing.jableTitle = cleanTitle;
            if (!string.IsNullOrWhiteSpace(best.Snippet)) existing.jableSnippet = best.Snippet;
            if (hasPub)
            {
                existing.jablePublishedText = pubTxt;
                if (pubUtc > DateTime.MinValue) existing.jablePublishedUtc = pubUtc.ToString("o");
                if (IsExactCalendarDate(pubTxt))
                {
                    existing.listingDateChecked = true;
                    existing.listingDateVer = 2;
                }
            }
            existing.checkedAtUtc = DateTime.UtcNow.ToString("o");
            VideoCacheStore.Set(item.Code, existing);
        }

        static void MarkNotFoundPreservingMetadata(VideoItem item)
        {
            item.JableMatched = false;
            item.JableMatchState = "not_found";
            item.MatchedJableUrl = null;

            // Preserve any previously fetched titleZh, introZh, introJp, studio, duration!
            var existing = VideoCacheStore.Get(item.Code) ?? new VideoCacheEntry { code = item.Code };
            existing.state = "not_found";
            existing.jableUrl = "";
            existing.hasChineseSub = false;
            existing.checkedAtUtc = DateTime.UtcNow.ToString("o");
            VideoCacheStore.Set(item.Code, existing);
        }

        static bool HasConfiguredApi(PushConfig cfg, out SearchEngineKind apiKind)
        {
            apiKind = SearchEngineKind.SerperApi;
            if (cfg == null || string.IsNullOrWhiteSpace(cfg.searchApiKey)) return false;
            if (string.Equals(cfg.searchApiProvider, "serper", StringComparison.OrdinalIgnoreCase))
            {
                apiKind = SearchEngineKind.SerperApi;
                return true;
            }
            if (string.Equals(cfg.searchApiProvider, "brave", StringComparison.OrdinalIgnoreCase))
            {
                apiKind = SearchEngineKind.BraveApi;
                return true;
            }
            return false;
        }

        public static void VerifySingle(VideoItem item, PushConfig cfg, WatchlistData wl, CancellationToken ct, Action<string> log)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Code)) return;

            // Do NOT remove existing cache entry before querying so metadata (titleZh/introZh/introJp/studio/duration) is never lost on failure!
            string query = "site:jable.tv \"" + item.Code + "\"";
            bool ok = false;
            int rawCnt = 0;
            string err = "";
            List<SearchHit> hits = new List<SearchHit>();

            SearchEngineKind apiKind;
            if (HasConfiguredApi(cfg, out apiKind))
            {
                hits = QueryWithHealthyEngines(new List<SearchEngineKind> { apiKind }, cfg, query, ct, out ok, out rawCnt, out err, log);
            }

            if (!ok && !ct.IsCancellationRequested)
            {
                bool bingCn;
                string diag;
                var engines = ProbeHealthyFreeEngines(cfg, ct, out bingCn, out diag, log);
                if (engines.Count > 0)
                {
                    hits = QueryWithHealthyEngines(engines, cfg, query, ct, out ok, out rawCnt, out err, log);
                }
            }

            var best = FindBestMatchForCode(hits, item.Code);
            if (best != null)
            {
                ApplyMatchHit(item, best);
                // If matched hit didn't show exact Jable 上市於 date, do one anchored query for 上市於/発売された
                if (!IsExactCalendarDate(item.JablePublishedText) && !ct.IsCancellationRequested)
                {
                    var activeEngines = HasConfiguredApi(cfg, out apiKind)
                        ? new List<SearchEngineKind> { apiKind }
                        : null;
                    if (activeEngines != null && activeEngines.Count > 0)
                    {
                        BackfillListingDates(new List<VideoItem> { item }, activeEngines, cfg, ct, null, log, null);
                    }
                }
            }
            else if (ok)
            {
                MarkNotFoundPreservingMetadata(item);
            }
            else
            {
                item.JableMatched = false;
                item.JableMatchState = "error";
            }
            VideoCacheStore.Save();
        }

        public static JableVerifyStats VerifyAll(
            List<VideoItem> items,
            PushConfig cfg,
            WatchlistData wl,
            CancellationToken ct,
            Action<int, int, string> onProgress,
            Action<string> log,
            bool forceRecheckNotFound,
            Action onBatchUpdated)
        {
            var stats = new JableVerifyStats();
            if (items == null || items.Count == 0) return stats;

            var toCheck = new List<VideoItem>();
            int total = items.Count;
            int done = 0;

            foreach (var it in items)
            {
                var cached = VideoCacheStore.Get(it.Code);
                if (VideoCacheStore.IsFreshMatched(cached))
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
                    if (cached != null) PreserveCachedMetadata(it, cached);
                    it.JableMatchState = "pending";
                    it.JableMatched = false;
                    toCheck.Add(it);
                }
            }

            if (onProgress != null && done > 0)
                onProgress(done, total, "命中本地缓存 " + done + " 部");
            if (done > 0 && onBatchUpdated != null)
                onBatchUpdated();

            List<SearchEngineKind> healthyEngines = null;
            SearchEngineKind apiKind;
            bool hasConfiguredApi = HasConfiguredApi(cfg, out apiKind);

            if (toCheck.Count == 0)
            {
                stats.ActiveEngine = "本地缓存";
                var needBackfillCached = CollectListingBackfillCandidates(items);
                if (needBackfillCached.Count > 0 && !ct.IsCancellationRequested)
                {
                    if (hasConfiguredApi)
                    {
                        healthyEngines = new List<SearchEngineKind> { apiKind };
                    }
                    else
                    {
                        bool bCn; string dg;
                        healthyEngines = ProbeHealthyFreeEngines(cfg, ct, out bCn, out dg, log);
                    }
                    if (healthyEngines != null && healthyEngines.Count > 0)
                    {
                        BackfillListingDates(needBackfillCached, healthyEngines, cfg, ct, onProgress, log, onBatchUpdated);
                        VideoCacheStore.Save();
                    }
                }
                else
                {
                    VideoCacheStore.Save();
                }
                return stats;
            }

            var batches = new List<List<VideoItem>>();
            const int batchSize = 4;
            for (int i = 0; i < toCheck.Count; i += batchSize)
            {
                batches.Add(toCheck.Skip(i).Take(batchSize).ToList());
            }

            int startBatchIndex = 0;
            var firstApiErr = "";

            if (hasConfiguredApi)
            {
                healthyEngines = new List<SearchEngineKind> { apiKind };
                stats.ActiveEngine = EngineDisplayName(apiKind);
                if (onProgress != null) onProgress(done, total, "直连 " + stats.ActiveEngine + " 核验中");

                // Execute first batch synchronously to validate API health with 0 extra API calls!
                // If API fails (401/403/429/network), record ApiErrorMessage and auto-fallback to healthy free engines!
                string q0 = BuildBatchQuery(batches[0]);
                bool ok0;
                int raw0;
                string err0;
                var hits0 = QueryWithHealthyEngines(healthyEngines, cfg, q0, ct, out ok0, out raw0, out err0, log);
                if (ct.IsCancellationRequested)
                {
                    VideoCacheStore.Save();
                    return stats;
                }

                if (ok0)
                {
                    // Process batch 0 immediately and run remaining batches in parallel on the API
                    ProcessBatchResults(batches[0], hits0, ok0, raw0, healthyEngines, cfg, ct, stats, ref done, total, onProgress, log, onBatchUpdated);
                    startBatchIndex = 1;
                }
                else
                {
                    firstApiErr = string.IsNullOrEmpty(err0) ? (EngineDisplayName(apiKind) + " 请求失败") : err0;
                    stats.ApiErrorMessage = firstApiErr;
                    if (log != null) log("付费/配置 API 核验失败（" + firstApiErr + "），自动尝试切换免费公开引擎...");
                    if (onProgress != null) onProgress(done, total, "API 异常，正在自动切换免费引擎...");

                    bool bingCn;
                    string diag;
                    var freeEngines = ProbeHealthyFreeEngines(cfg, ct, out bingCn, out diag, log);
                    stats.BingRedirectedToCn = bingCn;
                    stats.DiagnosticSummary = "【API 降级提示】" + firstApiErr + "\n\n" + diag;
                    if (freeEngines.Count > 0)
                    {
                        healthyEngines = freeEngines;
                        stats.ApiFallbackUsed = true;
                        stats.ActiveEngine = EngineDisplayName(freeEngines[0]) + " (API降级)";
                        if (onProgress != null) onProgress(done, total, "已降级至 " + EngineDisplayName(freeEngines[0]));
                        startBatchIndex = 0; // Re-run batch 0 on free engines!
                    }
                    else
                    {
                        stats.ProbeFailedAll = true;
                        stats.ActiveEngine = EngineDisplayName(apiKind) + " 失败(无可用降级)";
                        foreach (var it in toCheck)
                        {
                            it.JableMatched = false;
                            it.JableMatchState = "error";
                            stats.ErrorCount++;
                        }
                        VideoCacheStore.Save();
                        return stats;
                    }
                }
            }
            else
            {
                if (onProgress != null) onProgress(done, total, "正在探测可用公开搜索引擎...");
                bool bingCn;
                string diag;
                healthyEngines = ProbeHealthyFreeEngines(cfg, ct, out bingCn, out diag, log);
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

            var lockObj = new object();
            var remainingBatches = batches.Skip(startBatchIndex).ToList();
            if (remainingBatches.Count > 0 && !ct.IsCancellationRequested)
            {
                // Keep concurrency gentle (3 for APIs, 4 for Yahoo JP) to avoid burst soft-throttling returning empty organic[]
                int concurrency = (healthyEngines.Count > 0 && healthyEngines[0] == SearchEngineKind.YahooJp) ? 4 : 3;
                using (var sem = new SemaphoreSlim(concurrency))
                {
                    var tasks = remainingBatches.Select(batch => Task.Run(() =>
                    {
                        if (ct.IsCancellationRequested) return;
                        try { sem.Wait(ct); }
                        catch (OperationCanceledException) { return; }

                        try
                        {
                            if (ct.IsCancellationRequested) return;
                            string q = BuildBatchQuery(batch);
                            bool ok;
                            int rawCnt;
                            string batchErr;
                            var hits = QueryWithHealthyEngines(healthyEngines, cfg, q, ct, out ok, out rawCnt, out batchErr, log);
                            if (!ok && !string.IsNullOrEmpty(batchErr))
                            {
                                lock (lockObj) { if (string.IsNullOrEmpty(firstApiErr)) firstApiErr = batchErr; }
                            }
                            if (ct.IsCancellationRequested) return;

                            bool batchHadMatch = false;
                            foreach (var it in batch)
                            {
                                if (ct.IsCancellationRequested) break;
                                bool itemOk = ok;
                                var best = FindBestMatchForCode(hits, it.Code);

                                // Always verify misses individually for multi-code OR batches (popular codes or soft-throttled OR queries can omit valid codes)
                                if (best == null && ok && batch.Count > 1)
                                {
                                    bool subOk;
                                    int subRaw;
                                    string subErr;
                                    var subHits = QueryWithHealthyEngines(healthyEngines, cfg, "site:jable.tv \"" + it.Code + "\"", ct, out subOk, out subRaw, out subErr, log);
                                    itemOk = subOk;
                                    best = FindBestMatchForCode(subHits, it.Code);
                                }

                                lock (lockObj)
                                {
                                    if (best != null)
                                    {
                                        ApplyMatchHit(it, best);
                                        stats.MatchedCount++;
                                        batchHadMatch = true;
                                    }
                                    else if (itemOk)
                                    {
                                        MarkNotFoundPreservingMetadata(it);
                                        stats.NotFoundCount++;
                                    }
                                    else
                                    {
                                        it.JableMatched = false;
                                        it.JableMatchState = "error";
                                        stats.ErrorCount++;
                                    }

                                    done++;
                                    if (onProgress != null && !ct.IsCancellationRequested)
                                        onProgress(done, total, stats.ActiveEngine + " · " + it.Code);
                                }
                                VideoCacheStore.SaveIfDue(TimeSpan.FromSeconds(30));
                            }

                            if (batchHadMatch && onBatchUpdated != null && !ct.IsCancellationRequested)
                                onBatchUpdated();
                        }
                        finally
                        {
                            sem.Release();
                        }
                    })).ToArray();

                    Task.WaitAll(tasks);
                }
            }

            // Stage 2: 4-code batch backfill for exact Jable 上市於 / 発売された YYYY/MM/DD dates (runs once per matched video!)
            if (!ct.IsCancellationRequested && healthyEngines != null && healthyEngines.Count > 0)
            {
                var needBackfill = CollectListingBackfillCandidates(items);
                if (needBackfill.Count > 0)
                {
                    BackfillListingDates(needBackfill, healthyEngines, cfg, ct, onProgress, log, onBatchUpdated);
                }
            }

            VideoCacheStore.Save();

            if (hasConfiguredApi && !stats.ApiFallbackUsed)
            {
                var sbApi = new StringBuilder();
                sbApi.AppendLine("核验时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sbApi.AppendLine("当前引擎：" + stats.ActiveEngine + "（直连模式，已跳过免费引擎探测）");
                sbApi.AppendLine(string.Format("本次结果：请求 {0} 批，命中 {1} 部，未收录 {2} 部，失败 {3} 部（缓存命中 {4} 部）",
                    batches.Count, stats.MatchedCount, stats.NotFoundCount, stats.ErrorCount, stats.CachedCount));
                if (!string.IsNullOrEmpty(firstApiErr))
                {
                    sbApi.AppendLine("异常信息：" + firstApiErr);
                    if (string.IsNullOrEmpty(stats.ApiErrorMessage)) stats.ApiErrorMessage = firstApiErr;
                }
                stats.DiagnosticSummary = sbApi.ToString().Trim();
                try { Storage.AtomicWriteAllText(Program.ProbeLogPath, stats.DiagnosticSummary); } catch { }
            }
            return stats;
        }

        static readonly Regex RxAvWikiStreamDate = new Regex(
            @"配信(?:開始)?日[：:\s]*(?:</[^>]+>\s*<[^>]+>\s*)?(\d{4})[-/年](\d{1,2})[-/月](\d{1,2})",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static List<VideoItem> CollectListingBackfillCandidates(List<VideoItem> items)
        {
            var res = new List<VideoItem>();
            if (items == null) return res;
            var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in items)
            {
                if (it == null || !it.JableMatched || string.IsNullOrWhiteSpace(it.Code)) continue;
                if (IsExactCalendarDate(it.JablePublishedText)) continue;
                var cached = VideoCacheStore.Get(it.Code);
                if (cached != null && cached.listingDateVer >= 2) continue;
                if (seenCodes.Add(it.Code)) res.Add(it);
            }
            return res;
        }

        static bool TryFetchAvWikiListingDate(string code, CancellationToken ct, out string exactDate, out int exactAge, out DateTime exactUtc)
        {
            exactDate = "";
            exactAge = -1;
            exactUtc = DateTime.MinValue;
            if (string.IsNullOrWhiteSpace(code)) return false;
            try
            {
                string url = "https://av-wiki.net/" + Uri.EscapeDataString(code.Trim().ToLowerInvariant()) + "/";
                string html = Fetcher.HttpGet(url, "", 6500, ct);
                if (string.IsNullOrEmpty(html)) return false;
                var m = RxAvWikiStreamDate.Match(html);
                DateTime dt;
                if (m.Success && TryBuildDate(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, out dt))
                {
                    // Jable converts FANZA 配信開始日 (00:00 JST) to UTC (-1 calendar day) when showing 上市於
                    DateTime jableDt = dt.AddDays(-1);
                    exactDate = jableDt.ToString("yyyy/MM/dd");
                    exactAge = Math.Max(0, (int)(DateTime.UtcNow.Date - jableDt.Date).TotalDays);
                    exactUtc = DateTime.SpecifyKind(jableDt.Date, DateTimeKind.Utc);
                    return true;
                }
            }
            catch { }
            return false;
        }

        static void BackfillListingDates(
            List<VideoItem> candidates,
            List<SearchEngineKind> engines,
            PushConfig cfg,
            CancellationToken ct,
            Action<int, int, string> onProgress,
            Action<string> log,
            Action onBatchUpdated)
        {
            if (candidates == null || candidates.Count == 0 || engines == null || engines.Count == 0) return;

            var batches = new List<List<VideoItem>>();
            const int batchSize = 4;
            for (int i = 0; i < candidates.Count; i += batchSize)
            {
                batches.Add(candidates.Skip(i).Take(batchSize).ToList());
            }

            int done = 0;
            int total = candidates.Count;
            var lockObj = new object();
            const int concurrency = 3;

            using (var sem = new SemaphoreSlim(concurrency))
            {
                var tasks = batches.Select(batch => Task.Run(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    try { sem.Wait(ct); }
                    catch (OperationCanceledException) { return; }

                    try
                    {
                        if (ct.IsCancellationRequested) return;
                        string q = BuildListingDateBatchQuery(batch);
                        bool ok;
                        int rawCnt;
                        string err;
                        var hits = QueryWithHealthyEngines(engines, cfg, q, ct, out ok, out rawCnt, out err, log);
                        if (ct.IsCancellationRequested) return;

                        bool anyUpdated = false;
                        foreach (var it in batch)
                        {
                            if (ct.IsCancellationRequested) break;
                            string exactDate = "";
                            int exactAge = -1;
                            DateTime exactUtc = DateTime.MinValue;
                            bool foundExact = ok && TryFindExactListingDateInHits(hits, it.Code, out exactDate, out exactAge, out exactUtc);

                            // Layer 2b: Single-code Jable 上市於 fallback when multi-code OR batch crowded out this code!
                            bool singleOk = ok;
                            if (!foundExact && batch.Count > 1 && !ct.IsCancellationRequested)
                            {
                                bool sOk; int sRaw; string sErr;
                                string sq = "site:jable.tv \"" + it.Code + "\" (\"上市於\" OR \"発売された\")";
                                var sHits = QueryWithHealthyEngines(engines, cfg, sq, ct, out sOk, out sRaw, out sErr, log);
                                singleOk = sOk;
                                if (sOk) foundExact = TryFindExactListingDateInHits(sHits, it.Code, out exactDate, out exactAge, out exactUtc);
                            }

                            // Layer 3: Zero-cost AV-Wiki 配信開始日 (-1d JST->UTC) fallback for truncated snippets / CN-sub updated pages
                            if (!foundExact && !ct.IsCancellationRequested)
                            {
                                foundExact = TryFetchAvWikiListingDate(it.Code, ct, out exactDate, out exactAge, out exactUtc);
                            }

                            lock (lockObj)
                            {
                                var existing = VideoCacheStore.Get(it.Code);
                                if (foundExact)
                                {
                                    it.JablePublishedText = exactDate;
                                    it.JableAgeDays = exactAge;
                                    if (existing != null)
                                    {
                                        existing.jablePublishedText = exactDate;
                                        existing.jablePublishedUtc = exactUtc.ToString("o");
                                        existing.listingDateChecked = true;
                                        existing.listingDateVer = 2;
                                        VideoCacheStore.Set(it.Code, existing);
                                    }
                                    anyUpdated = true;
                                }
                                else if (singleOk && existing != null)
                                {
                                    existing.listingDateChecked = true;
                                    existing.listingDateVer = 2;
                                    VideoCacheStore.Set(it.Code, existing);
                                }

                                done++;
                                if (onProgress != null && !ct.IsCancellationRequested)
                                    onProgress(done, total, "提取 Jable 上市日期 · " + it.Code);
                            }
                        }

                        if (anyUpdated && onBatchUpdated != null && !ct.IsCancellationRequested)
                            onBatchUpdated();
                    }
                    finally
                    {
                        sem.Release();
                    }
                })).ToArray();

                Task.WaitAll(tasks);
            }
        }

        static string BuildListingDateBatchQuery(List<VideoItem> batch)
        {
            if (batch.Count == 1)
                return "site:jable.tv \"" + batch[0].Code + "\" (\"上市於\" OR \"発売された\")";
            return "site:jable.tv (" + string.Join(" OR ", batch.Select(x => "\"" + x.Code + "\"")) + ") (\"上市於\" OR \"発売された\")";
        }

        static bool TryFindExactListingDateInHits(List<SearchHit> hits, string code, out string exactDate, out int exactAge, out DateTime exactUtc)
        {
            exactDate = "";
            exactAge = -1;
            exactUtc = DateTime.MinValue;
            if (hits == null || hits.Count == 0 || string.IsNullOrWhiteSpace(code)) return false;

            string codeLower = code.Trim().ToLowerInvariant();
            int bestConf = 0;
            foreach (var h in hits)
            {
                if (h == null || string.IsNullOrEmpty(h.Slug)) continue;
                bool isSub;
                if (EvaluateSlugScore(h.Slug.ToLowerInvariant(), codeLower, out isSub) <= 0) continue;

                string txt;
                int age;
                DateTime utc;
                int conf;
                if (TryExtractJablePublishInfoWithConfidence(h.Snippet, h.ApiDate, DateTime.UtcNow, out txt, out age, out utc, out conf)
                    && conf >= 3 && IsExactCalendarDate(txt) && conf > bestConf)
                {
                    bestConf = conf;
                    exactDate = txt;
                    exactAge = age;
                    exactUtc = utc;
                    if (bestConf >= 4) return true;
                }
            }
            return bestConf >= 3;
        }

        static string BuildBatchQuery(List<VideoItem> batch)
        {
            if (batch.Count == 1)
                return "site:jable.tv \"" + batch[0].Code + "\"";
            return "site:jable.tv (" + string.Join(" OR ", batch.Select(x => "\"" + x.Code + "\"")) + ")";
        }

        static void ProcessBatchResults(
            List<VideoItem> batch,
            List<SearchHit> hits,
            bool ok,
            int rawCnt,
            List<SearchEngineKind> healthyEngines,
            PushConfig cfg,
            CancellationToken ct,
            JableVerifyStats stats,
            ref int done,
            int total,
            Action<int, int, string> onProgress,
            Action<string> log,
            Action onBatchUpdated)
        {
            bool batchHadMatch = false;
            foreach (var it in batch)
            {
                if (ct.IsCancellationRequested) break;
                bool itemOk = ok;
                var best = FindBestMatchForCode(hits, it.Code);

                if (best == null && ok && batch.Count > 1)
                {
                    bool subOk;
                    int subRaw;
                    string subErr;
                    var subHits = QueryWithHealthyEngines(healthyEngines, cfg, "site:jable.tv \"" + it.Code + "\"", ct, out subOk, out subRaw, out subErr, log);
                    itemOk = subOk;
                    best = FindBestMatchForCode(subHits, it.Code);
                }

                if (best != null)
                {
                    ApplyMatchHit(it, best);
                    stats.MatchedCount++;
                    batchHadMatch = true;
                }
                else if (itemOk)
                {
                    MarkNotFoundPreservingMetadata(it);
                    stats.NotFoundCount++;
                }
                else
                {
                    it.JableMatched = false;
                    it.JableMatchState = "error";
                    stats.ErrorCount++;
                }

                done++;
                if (onProgress != null && !ct.IsCancellationRequested)
                    onProgress(done, total, stats.ActiveEngine + " · " + it.Code);
            }

            if (batchHadMatch && onBatchUpdated != null && !ct.IsCancellationRequested)
                onBatchUpdated();
        }
    }
}
