using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace JableTop20Tracker
{
    static class HttpHelper
    {
        public const string DefaultUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

        class HostIPv4CacheEntry
        {
            public bool HasIPv4;
            public DateTime CheckedUtc;
        }

        static readonly ConcurrentDictionary<string, HostIPv4CacheEntry> HostIPv4Cache =
            new ConcurrentDictionary<string, HostIPv4CacheEntry>(StringComparer.OrdinalIgnoreCase);

        static bool HostHasIPv4(string host)
        {
            if (string.IsNullOrWhiteSpace(host)) return false;
            IPAddress ip;
            if (IPAddress.TryParse(host, out ip))
                return ip.AddressFamily == AddressFamily.InterNetwork;

            HostIPv4CacheEntry cached;
            if (HostIPv4Cache.TryGetValue(host, out cached) && (DateTime.UtcNow - cached.CheckedUtc) < TimeSpan.FromMinutes(5))
                return cached.HasIPv4;

            bool hasV4 = false;
            try
            {
                var addrs = Dns.GetHostAddresses(host);
                for (int i = 0; i < addrs.Length; i++)
                {
                    if (addrs[i].AddressFamily == AddressFamily.InterNetwork)
                    {
                        hasV4 = true;
                        break;
                    }
                }
            }
            catch { }

            HostIPv4Cache[host] = new HostIPv4CacheEntry { HasIPv4 = hasV4, CheckedUtc = DateTime.UtcNow };
            return hasV4;
        }

        /// <summary>
        /// Forces .NET Framework 4.x HttpWebRequest to prefer IPv4 over IPv6 when IPv4 is available.
        /// Prevents Clash/Mihomo TUN Fake-IP (198.18.x.x) from leaking through poisoned/blocked IPv6 AAAA records.
        /// Falls back seamlessly to IPv6 on IPv6-only networks.
        /// </summary>
        public static IPEndPoint PreferIPv4BindDelegate(ServicePoint sp, IPEndPoint remoteEndPoint, int retryCount)
        {
            if (remoteEndPoint != null
                && remoteEndPoint.AddressFamily == AddressFamily.InterNetworkV6
                && retryCount == 0
                && sp != null
                && sp.Address != null
                && HostHasIPv4(sp.Address.Host))
            {
                throw new InvalidOperationException("Prefer IPv4 over IPv6 when IPv4 is available");
            }
            return null;
        }

        static HttpHelper()
        {
            // Pre-bind IPv4-first on common redirect target hosts (ServicePoint does not inherit delegate across 301/302 host changes)
            string[] redirectHosts = new string[]
            {
                "https://video.dmm.co.jp/",
                "https://www.dmm.co.jp/",
                "https://pics.dmm.co.jp/",
                "https://awsimgsrc.dmm.co.jp/",
                "https://search.yahoo.co.jp/",
                "https://www.bing.com/",
                "https://global.bing.com/",
                "https://cn.bing.com/",
                "https://lite.duckduckgo.com/",
                "https://github.com/",
                "https://api.github.com/",
                "https://objects.githubusercontent.com/",
                "https://release-assets.githubusercontent.com/"
            };
            for (int i = 0; i < redirectHosts.Length; i++)
            {
                try
                {
                    var sp = ServicePointManager.FindServicePoint(new Uri(redirectHosts[i]));
                    sp.Expect100Continue = false;
                    sp.BindIPEndPointDelegate = PreferIPv4BindDelegate;
                }
                catch { }
            }
        }

        public static void ApplyNetworkTuning(HttpWebRequest req)
        {
            if (req == null) return;
            try
            {
                req.ServicePoint.Expect100Continue = false;
                req.ServicePoint.BindIPEndPointDelegate = PreferIPv4BindDelegate;
            }
            catch { }
        }

        static Encoding ResolveResponseEncoding(HttpWebResponse resp)
        {
            if (resp != null)
            {
                string cs = resp.CharacterSet;
                if (!string.IsNullOrWhiteSpace(cs))
                {
                    cs = cs.Trim().Trim('"', '\'');
                    if (cs.Equals("utf8", StringComparison.OrdinalIgnoreCase)) cs = "utf-8";
                    try { return Encoding.GetEncoding(cs); }
                    catch { }
                }
            }
            return Encoding.UTF8;
        }

        static bool IsTransientWebError(WebException wex, out int statusCode)
        {
            statusCode = 0;
            if (wex == null) return false;
            using (var r = wex.Response as HttpWebResponse)
            {
                if (r != null)
                {
                    statusCode = (int)r.StatusCode;
                    return statusCode >= 500 || statusCode == 408 || statusCode == 429;
                }
            }
            return wex.Status == WebExceptionStatus.Timeout
                || wex.Status == WebExceptionStatus.ConnectFailure
                || wex.Status == WebExceptionStatus.ConnectionClosed
                || wex.Status == WebExceptionStatus.ReceiveFailure
                || wex.Status == WebExceptionStatus.SendFailure
                || wex.Status == WebExceptionStatus.KeepAliveFailure
                || wex.Status == WebExceptionStatus.NameResolutionFailure;
        }

        public static T ExecuteWithRetry<T>(Func<T> action, CancellationToken ct, int maxRetries)
        {
            int attempt = 0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    return action();
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (WebException wex)
                {
                    if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                    int sc;
                    if (attempt < maxRetries && IsTransientWebError(wex, out sc))
                    {
                        attempt++;
                        WaitCancellable(350 * attempt, ct);
                        continue;
                    }
                    throw;
                }
            }
        }

        public static void WaitCancellable(int delayMs, CancellationToken ct)
        {
            if (delayMs <= 0) return;
            if (ct.CanBeCanceled)
            {
                if (ct.WaitHandle.WaitOne(delayMs))
                    ct.ThrowIfCancellationRequested();
            }
            else
            {
                Thread.Sleep(delayMs);
            }
        }

        public static string GetWithMeta(
            string url,
            string cookie,
            int timeoutMs,
            CancellationToken ct,
            out string finalHost,
            out int statusCode,
            string acceptLanguage,
            string referer,
            int maxRetries)
        {
            string outHost = "";
            int outCode = 0;

            string body = ExecuteWithRetry(() =>
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                ApplyNetworkTuning(req);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.KeepAlive = true;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.UserAgent = DefaultUserAgent;
                req.Accept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";
                req.Headers.Add("Accept-Language", string.IsNullOrEmpty(acceptLanguage) ? "zh-CN,zh;q=0.9,ja;q=0.8,en;q=0.7" : acceptLanguage);
                if (!string.IsNullOrEmpty(cookie)) req.Headers.Add("Cookie", cookie);
                if (!string.IsNullOrEmpty(referer)) req.Referer = referer;

                using (ct.Register(() => { try { req.Abort(); } catch { } }))
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    outCode = (int)resp.StatusCode;
                    outHost = resp.ResponseUri != null ? resp.ResponseUri.Host : "";
                    Encoding enc = ResolveResponseEncoding(resp);
                    using (var stream = resp.GetResponseStream())
                    {
                        if (stream == null) return "";
                        using (var sr = new StreamReader(stream, enc, true))
                            return sr.ReadToEnd();
                    }
                }
            }, ct, maxRetries);

            finalHost = outHost;
            statusCode = outCode;
            return body;
        }

        public static string PostFormWithMeta(
            string url,
            string formBody,
            string cookie,
            int timeoutMs,
            CancellationToken ct,
            out string finalHost,
            out int statusCode,
            int maxRetries)
        {
            string outHost = "";
            int outCode = 0;

            string body = ExecuteWithRetry(() =>
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                ApplyNetworkTuning(req);
                req.Method = "POST";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.KeepAlive = true;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.UserAgent = DefaultUserAgent;
                req.ContentType = "application/x-www-form-urlencoded; charset=utf-8";
                req.Accept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";
                if (!string.IsNullOrEmpty(cookie)) req.Headers.Add("Cookie", cookie);

                byte[] bytes = Encoding.UTF8.GetBytes(formBody ?? "");
                req.ContentLength = bytes.Length;

                using (ct.Register(() => { try { req.Abort(); } catch { } }))
                {
                    using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    {
                        outCode = (int)resp.StatusCode;
                        outHost = resp.ResponseUri != null ? resp.ResponseUri.Host : "";
                        Encoding enc = ResolveResponseEncoding(resp);
                        using (var stream = resp.GetResponseStream())
                        {
                            if (stream == null) return "";
                            using (var sr = new StreamReader(stream, enc, true))
                                return sr.ReadToEnd();
                        }
                    }
                }
            }, ct, maxRetries);

            finalHost = outHost;
            statusCode = outCode;
            return body;
        }
    }

    static class Fetcher
    {
        static readonly Regex RxLi = new Regex(@"<li\b[^>]*>[\s\S]*?</li>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxCid = new Regex(@"cid=([a-z0-9_]+)/?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxDmmTxt = new Regex(@"<span\s+class=""txt""[^>]*>([\s\S]*?)</span>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxImgAlt = new Regex(@"<img[^>]+alt=""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxImgSrc = new Regex(@"<img[^>]+(?:data-src|src)=""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxSublink = new Regex(@"<p\s+class=""sublink""[^>]*>([\s\S]*?)</p>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxReleaseDate = new Regex(@"(?:発売日|配信開始日)[：:]\s*(\d{4}/\d{2}/\d{2})", RegexOptions.Compiled);
        static readonly Regex RxAvWikiArticle = new Regex(@"<article[^>]*archive-list[\s\S]*?</article\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxAvWikiActress = new Regex(@"<li\s+class=""actress-name""[^>]*>([\s\S]*?)</li>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxAvWikiCode = new Regex(@"<i\s+class=""fa fa-circle-o""[^>]*></i>\s*([A-Z0-9-]{4,20})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxAvWikiDataSrc = new Regex(@"data-src=""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxAvWikiReadMore = new Regex(@"<div\s+class=""read-more""[^>]*><a[^>]+href=""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxHtmlTag = new Regex(@"<[^>]+>", RegexOptions.Compiled);

        // Known 3-digit FANZA digital amateur studio codes (e.g. 259LUXU-1234, 200GANA-2987, 300MIUM-1234)
        static readonly Regex RxCidAmateur3Digit = new Regex(
            @"^(200gana|259luxu|300mium|300ntk|300maan|261ara|277dcv|230ore|348ntr|390jac|420hoi|435mfc|459ten|326eva|336knb)0*(\d{3,4})(?:[a-z]{1,2})?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Alphanumeric studio codes such as T28-654 (55t28654 / t2800654)
        static readonly Regex RxCidAlphaNumStudio = new Regex(
            @"^(?:[a-z]_\d+|4k|8k|uhd|tk|k\d+|\d+)?([a-z]\d{2})0*(\d{3,4})(?:[a-z]{1,2})?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Standard DMM cid normalization:
        // Strips 4k/8k/uhd/bd/vr edition prefixes BEFORE studio letters and distributor digits
        // Examples: 4ksnos525 -> SNOS-525, tkjur948 -> JUR-948, k9snos497 -> SNOS-497,
        //           118abf346 -> ABF-346, 1start665 -> START-665, h_1133sods00099 -> SODS-099
        static readonly Regex RxCidNorm = new Regex(
            @"^(?:[a-z]_\d+|4k|8k|uhd|tk|k\d+|bd(?=[a-z]{3,6}\d)|vr(?=[a-z]{3,6}\d)|\d+)*([a-z]{2,6})0*(\d{3,4})(?:[a-z]{1,2})?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly Regex RxBonusCid = new Regex(
            @"^(?:tk|k\d+|4k|8k|uhd|9(?=[a-z]{2,6}\d)|bd(?=[a-z]{3,6}\d))",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static readonly Regex RxValidVideoCode = new Regex(
            @"^(?:\d{3}[A-Z]{2,6}|[A-Z]\d{2}|[A-Z]{2,6})-\d{3,4}$",
            RegexOptions.Compiled);

        public static string HttpGetWithMeta(string url, string cookie, int timeoutMs, CancellationToken ct, out string finalHost, out int statusCode)
        {
            return HttpHelper.GetWithMeta(url, cookie, timeoutMs, ct, out finalHost, out statusCode, null, null, 1);
        }

        public static string HttpGetWithMeta(string url, string cookie, int timeoutMs, out string finalHost, out int statusCode)
        {
            return HttpHelper.GetWithMeta(url, cookie, timeoutMs, CancellationToken.None, out finalHost, out statusCode, null, null, 1);
        }

        public static string HttpPostForm(string url, string formBody, string cookie, int timeoutMs, CancellationToken ct, out string finalHost, out int statusCode)
        {
            return HttpHelper.PostFormWithMeta(url, formBody, cookie, timeoutMs, ct, out finalHost, out statusCode, 1);
        }

        public static string HttpPostForm(string url, string formBody, string cookie, int timeoutMs, out string finalHost, out int statusCode)
        {
            return HttpHelper.PostFormWithMeta(url, formBody, cookie, timeoutMs, CancellationToken.None, out finalHost, out statusCode, 1);
        }

        public static string HttpGet(string url, string cookie)
        {
            return HttpGet(url, cookie, 6500, CancellationToken.None);
        }

        public static string HttpGet(string url, string cookie, int timeoutMs)
        {
            return HttpGet(url, cookie, timeoutMs, CancellationToken.None);
        }

        public static string HttpGet(string url, string cookie, int timeoutMs, CancellationToken ct)
        {
            string h;
            int sc;
            return HttpHelper.GetWithMeta(url, cookie, timeoutMs, ct, out h, out sc, null, null, 1);
        }

        public static string CleanText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = RxHtmlTag.Replace(s, " ");
            s = WebUtility.HtmlDecode(s);
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s;
        }

        public static string NormalizeCid(string cid)
        {
            if (string.IsNullOrEmpty(cid)) return null;
            string low = cid.Trim().ToLowerInvariant();

            var mAm = RxCidAmateur3Digit.Match(low);
            if (mAm.Success)
            {
                return mAm.Groups[1].Value.ToUpperInvariant() + "-" + mAm.Groups[2].Value;
            }

            var mAn = RxCidAlphaNumStudio.Match(low);
            if (mAn.Success)
            {
                string st = mAn.Groups[1].Value.ToUpperInvariant();
                if (st == "T28" || st == "S28" || st == "M28")
                {
                    return st + "-" + mAn.Groups[2].Value;
                }
            }

            var m = RxCidNorm.Match(low);
            if (!m.Success) return null;
            string prefix = m.Groups[1].Value.ToUpperInvariant();
            string num = m.Groups[2].Value;
            if (prefix == "CL" || prefix == "BK" || prefix == "BOD") return null;
            return prefix + "-" + num;
        }

        static bool IsLimitedOrBonusCid(string rawCid)
        {
            if (string.IsNullOrWhiteSpace(rawCid)) return false;
            return RxBonusCid.IsMatch(rawCid.Trim());
        }

        public static int GetReleaseDateSortKey(string relDate)
        {
            if (string.IsNullOrWhiteSpace(relDate)) return 0;
            string s = relDate.Trim();
            DateTime dt;
            if (DateTime.TryParseExact(s, "yyyy/MM/dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
            {
                return dt.Year * 10000 + dt.Month * 100 + dt.Day;
            }
            if (s == "最新发售" || s == "最新出道" || s == "最新收录")
            {
                DateTime approx = DateTime.Today.AddDays(-7);
                return approx.Year * 10000 + approx.Month * 100 + approx.Day;
            }
            if (s == "近期出道")
            {
                DateTime approx = DateTime.Today.AddDays(-30);
                return approx.Year * 10000 + approx.Month * 100 + approx.Day;
            }
            return 0;
        }

        // Full actress alias equivalence groups (CN + JP + renames) for matching DMM/AV-Wiki titles & actress tags
        static readonly string[][] AliasGroups = new string[][]
        {
            new[] { "河北彩花", "河北彩伽" },
            new[] { "凪ひかる", "凪光", "汐世", "有栖花あか", "有栖花绯", "有栖花緋" },
            new[] { "楓カレン", "枫可怜", "楓可憐", "田中レモン", "田中柠檬", "田中檸檬" },
            new[] { "本郷愛", "本乡爱", "本鄉愛", "二階堂夢", "二阶堂梦" },
            new[] { "美谷朱音", "美谷朱里" },
            new[] { "一宮るい", "一宮留衣", "一宫留衣", "一宫琉衣", "一宮琉衣" },
            new[] { "新ありな", "新有菜", "橋本ありな", "桥本有菜", "橋本有菜" },
            new[] { "山岸あや花", "山岸绮花", "山岸綺花", "山岸逢花" },
            new[] { "鷲尾めい", "鹫尾芽衣", "筧ジュン", "笕纯" },
            new[] { "小日向みゆう", "小日向美优", "小日向美優", "清原みゆう", "清原美优" },
            new[] { "安齋らら", "安斋拉拉", "宇都宮しをん", "宇都宫紫苑", "RION" },
            new[] { "miru", "坂道みる", "坂道美琉" },
            new[] { "葵いぶき", "葵伊吹", "翼あおい", "翼葵" },
            new[] { "児玉七海", "儿玉七海", "小倉七海", "小仓七海" },
            new[] { "花アリス", "花爱丽丝", "乙白さやか", "乙白沙也加" },
            new[] { "絵麗奈", "绘丽奈", "素海霖" },
            new[] { "明里つむぎ", "明里䌷", "明里紬" },
            new[] { "瀬戸環奈", "濑户环奈", "瀨戶環奈" },
            new[] { "桜空もも", "樱空桃", "櫻空桃" },
            new[] { "竹内有紀", "竹内有纪", "竹內有紀" },
            new[] { "小沢菜穂", "小泽菜穗", "小澤菜穗" },
            new[] { "深田えいみ", "深田咏美", "深田詠美", "天海こころ" },
            new[] { "桜もこ", "樱萌子", "櫻萌子" }
        };

        // Verified Japanese stage-name renames used for parallel fallback queries on DMM & AV-Wiki
        static readonly string[][] JpRenameQueryGroups = new string[][]
        {
            new[] { "河北彩花", "河北彩伽" },
            new[] { "新ありな", "橋本ありな" },
            new[] { "凪ひかる", "汐世", "有栖花あか" },
            new[] { "楓カレン", "田中レモン" },
            new[] { "本郷愛", "二階堂夢" },
            new[] { "美谷朱音", "美谷朱里" },
            new[] { "一宮るい", "一宮留衣" },
            new[] { "山岸あや花", "山岸逢花" },
            new[] { "鷲尾めい", "筧ジュン" },
            new[] { "小日向みゆう", "清原みゆう" },
            new[] { "安齋らら", "宇都宮しをん" },
            new[] { "miru", "坂道みる" },
            new[] { "葵いぶき", "翼あおい" },
            new[] { "児玉七海", "小倉七海" },
            new[] { "花アリス", "乙白さやか" }
        };

        static string GetPrimaryJpRenameAlias(string queryName, out bool aliasIsNewer)
        {
            aliasIsNewer = false;
            if (string.IsNullOrWhiteSpace(queryName)) return null;
            string q = queryName.Trim();
            for (int i = 0; i < JpRenameQueryGroups.Length; i++)
            {
                var grp = JpRenameQueryGroups[i];
                int hitIdx = -1;
                for (int j = 0; j < grp.Length; j++)
                {
                    if (string.Equals(grp[j], q, StringComparison.OrdinalIgnoreCase))
                    {
                        hitIdx = j;
                        break;
                    }
                }
                if (hitIdx >= 0)
                {
                    // grp[0] is always the current/latest stage name
                    aliasIsNewer = (hitIdx != 0);
                    return hitIdx == 0 ? grp[1] : grp[0];
                }
            }
            return null;
        }

        static bool ActressMatches(string haystack, ActressInfo a)
        {
            if (string.IsNullOrEmpty(haystack) || a == null) return false;
            string jp = (a.jpName ?? "").Trim();
            string cn = (a.name ?? "").Trim();
            string baseCn = !string.IsNullOrEmpty(cn) ? cn.Split(' ')[0].Trim() : "";

            if (!string.IsNullOrEmpty(jp) && haystack.IndexOf(jp, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (baseCn.Length >= 2 && haystack.IndexOf(baseCn, StringComparison.OrdinalIgnoreCase) >= 0) return true;

            for (int i = 0; i < AliasGroups.Length; i++)
            {
                var grp = AliasGroups[i];
                bool inGroup = false;
                for (int j = 0; j < grp.Length; j++)
                {
                    string alias = grp[j];
                    if ((!string.IsNullOrEmpty(jp) && string.Equals(alias, jp, StringComparison.OrdinalIgnoreCase))
                        || (!string.IsNullOrEmpty(baseCn) && string.Equals(alias, baseCn, StringComparison.OrdinalIgnoreCase))
                        || (!string.IsNullOrEmpty(cn) && string.Equals(alias, cn, StringComparison.OrdinalIgnoreCase)))
                    {
                        inGroup = true;
                        break;
                    }
                }
                if (inGroup)
                {
                    for (int j = 0; j < grp.Length; j++)
                    {
                        if (haystack.IndexOf(grp[j], StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    }
                }
            }
            return false;
        }

        static void ParseDmmCatalogHtml(
            string html,
            bool isDigital,
            ActressInfo actress,
            string queryName,
            HashSet<string> seenSet,
            HashSet<string> favSet,
            PushConfig cfg,
            Dictionary<string, VideoItem> byCode)
        {
            if (string.IsNullOrEmpty(html)) return;
            int regularAdded = 0;
            int totalAdded = 0;
            int targetRegular = Math.Max(8, cfg.maxPerActress * 2);
            string detailPrefix = isDigital
                ? "https://www.dmm.co.jp/digital/videoa/-/detail/=/cid="
                : "https://www.dmm.co.jp/mono/dvd/-/detail/=/cid=";
            string srcLabel = isDigital ? "FANZA配信" : "DMM";

            foreach (Match liM in RxLi.Matches(html))
            {
                if (regularAdded >= targetRegular || totalAdded >= 64) break;
                string li = liM.Value;
                var cidM = RxCid.Match(li);
                if (!cidM.Success) continue;

                string rawCid = cidM.Groups[1].Value;
                string code = NormalizeCid(rawCid);
                if (code == null) continue;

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

                bool isReserve = li.IndexOf("statusbox-st-reserve", StringComparison.OrdinalIgnoreCase) >= 0
                    || li.IndexOf("予約", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isNewBadge = li.IndexOf("ico-st-new", StringComparison.OrdinalIgnoreCase) >= 0;
                if (isReserve && !cfg.includeUpcoming) continue;

                string relDate = "";
                var rdM = RxReleaseDate.Match(li);
                if (rdM.Success) relDate = rdM.Groups[1].Value;

                // Skip catalog items with explicit DMM release date older than 1 year (365 days)
                if (!string.IsNullOrEmpty(relDate))
                {
                    DateTime parsedRel;
                    if (DateTime.TryParseExact(relDate, "yyyy/MM/dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsedRel))
                    {
                        if (parsedRel < DateTime.Today.AddDays(-365)) continue;
                    }
                }

                string cover = "";
                var imgM = RxImgSrc.Match(li);
                if (imgM.Success)
                {
                    cover = imgM.Groups[1].Value;
                    if (cover.StartsWith("//")) cover = "https:" + cover;
                }

                bool isLimitedDup = IsLimitedOrBonusCid(rawCid);
                if (byCode.ContainsKey(code))
                {
                    var ex = byCode[code];
                    if (isDigital)
                    {
                        if (ex.Source.IndexOf("配信", StringComparison.Ordinal) < 0)
                            ex.Source += "+配信";
                        if (string.IsNullOrEmpty(ex.CoverUrl) && !string.IsNullOrEmpty(cover)) ex.CoverUrl = cover;
                        if ((string.IsNullOrEmpty(ex.ReleaseDate) || ex.ReleaseDate == "-") && !string.IsNullOrEmpty(relDate))
                            ex.ReleaseDate = relDate;
                    }
                    else if (!isLimitedDup)
                    {
                        if (!string.IsNullOrEmpty(title)) ex.Title = title;
                        if (!string.IsNullOrEmpty(relDate)) ex.ReleaseDate = relDate;
                        if (!string.IsNullOrEmpty(cover)) ex.CoverUrl = cover;
                        ex.DetailUrl = detailPrefix + rawCid + "/";
                    }
                    continue;
                }

                var item = new VideoItem
                {
                    ActressRank = actress.rank,
                    ActressName = actress.name,
                    ActressJpName = queryName,
                    Code = code,
                    Title = title,
                    StatusTag = isReserve ? "预约" : (isNewBadge ? "新作" : "近期"),
                    ReleaseDate = string.IsNullOrEmpty(relDate) ? (isNewBadge ? "最新发售" : "-") : relDate,
                    Source = srcLabel,
                    DetailUrl = detailPrefix + rawCid + "/",
                    CoverUrl = cover,
                    IsNew = !seenSet.Contains(code),
                    IsFavorite = favSet.Contains(code)
                };
                byCode[code] = item;
                totalAdded++;
                if (GetCatalogPriorityTier(item) == 0) regularAdded++;
            }
        }

        static void ParseAvWikiCatalogHtml(
            string avwHtml,
            string avwUrl,
            ActressInfo actress,
            string queryName,
            HashSet<string> seenSet,
            HashSet<string> favSet,
            PushConfig cfg,
            Dictionary<string, VideoItem> byCode)
        {
            if (string.IsNullOrEmpty(avwHtml)) return;
            int targetRegular = Math.Max(6, cfg.maxPerActress);
            int regularAdded = 0;
            int totalAdded = 0;
            foreach (Match artM in RxAvWikiArticle.Matches(avwHtml))
            {
                if (regularAdded >= targetRegular || totalAdded >= 20) break;
                string art = artM.Value;

                var codeM = RxAvWikiCode.Match(art);
                if (!codeM.Success) continue;
                string code = codeM.Groups[1].Value.Trim().ToUpperInvariant();
                if (!RxValidVideoCode.IsMatch(code)) continue;

                string actText = "";
                var actM = RxAvWikiActress.Match(art);
                if (actM.Success) actText = CleanText(actM.Groups[1].Value);

                string title = "";
                var altM = RxImgAlt.Match(art);
                if (altM.Success) title = CleanText(altM.Groups[1].Value);

                if (!ActressMatches(actText, actress) && !ActressMatches(title, actress)) continue;

                if (byCode.ContainsKey(code))
                {
                    if (byCode[code].Source.IndexOf("AVWiki", StringComparison.OrdinalIgnoreCase) < 0)
                        byCode[code].Source += "+AVWiki";
                    continue;
                }

                string cover = "";
                var dsM = RxAvWikiDataSrc.Match(art);
                if (dsM.Success) cover = CoverImageCache.NormalizeCoverUrl(dsM.Groups[1].Value);

                string detail = avwUrl;
                var rmM = RxAvWikiReadMore.Match(art);
                if (rmM.Success) detail = rmM.Groups[1].Value;

                var avwItem = new VideoItem
                {
                    ActressRank = actress.rank,
                    ActressName = actress.name,
                    ActressJpName = queryName,
                    Code = code,
                    Title = title,
                    StatusTag = "收录",
                    ReleaseDate = "-",
                    Source = "AVWiki",
                    DetailUrl = detail,
                    CoverUrl = cover,
                    IsNew = !seenSet.Contains(code),
                    IsFavorite = favSet.Contains(code)
                };
                byCode[code] = avwItem;
                totalAdded++;
                if (GetCatalogPriorityTier(avwItem) == 0) regularAdded++;
            }
        }

        public static List<VideoItem> FetchForActress(
            ActressInfo actress,
            HashSet<string> seenSet,
            HashSet<string> favSet,
            PushConfig cfg,
            CancellationToken ct,
            Action<string> log)
        {
            ct.ThrowIfCancellationRequested();
            var byCode = new Dictionary<string, VideoItem>(StringComparer.OrdinalIgnoreCase);
            string queryName = string.IsNullOrWhiteSpace(actress.jpName) ? actress.name : actress.jpName.Trim();
            string encName = Uri.EscapeDataString(queryName);
            bool aliasIsNewer;
            string aliasName = GetPrimaryJpRenameAlias(queryName, out aliasIsNewer);
            string encAlias = !string.IsNullOrEmpty(aliasName) ? Uri.EscapeDataString(aliasName) : null;

            string dmmHtml = null;
            string digitalHtml = null;
            string avwHtml = null;
            string aliasDmmHtml = null;
            string aliasAvwHtml = null;

            // Use limit=120 on DMM DVD so heavy OFJE/MIZD compilations & BD/bonus duplicates don't crowd out solo releases
            string dmmUrl = "https://www.dmm.co.jp/mono/dvd/-/search/=/searchstr=" + encName + "/limit=120/sort=date/";
            string digitalUrl = "https://www.dmm.co.jp/digital/videoa/-/list/search/=/?searchstr=" + encName;
            string avwUrl = "https://av-wiki.net/?s=" + encName;
            string aliasDmmUrl = encAlias != null ? ("https://www.dmm.co.jp/mono/dvd/-/search/=/searchstr=" + encAlias + "/limit=120/sort=date/") : null;
            string aliasAvwUrl = encAlias != null ? ("https://av-wiki.net/?s=" + encAlias) : null;

            var tasks = new List<Task>();
            tasks.Add(Task.Run(() =>
            {
                try { dmmHtml = HttpGet(dmmUrl, "age_check_done=1", 9000, ct); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { if (log != null) log(string.Format("[{0}] DMM DVD 查询失败: {1}", actress.name, ex.Message)); }
            }));
            tasks.Add(Task.Run(() =>
            {
                try { digitalHtml = HttpGet(digitalUrl, "age_check_done=1", 6500, ct); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { if (log != null) log(string.Format("[{0}] FANZA 配信查询失败: {1}", actress.name, ex.Message)); }
            }));
            tasks.Add(Task.Run(() =>
            {
                try { avwHtml = HttpGet(avwUrl, "", 9000, ct); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { if (log != null) log(string.Format("[{0}] AV-Wiki 查询失败: {1}", actress.name, ex.Message)); }
            }));

            // Parallel fallback queries for actresses with known Japanese stage-name renames (e.g. 河北彩伽 <-> 河北彩花)
            if (!string.IsNullOrEmpty(aliasDmmUrl))
            {
                tasks.Add(Task.Run(() =>
                {
                    try { aliasDmmHtml = HttpGet(aliasDmmUrl, "age_check_done=1", 9000, ct); }
                    catch { }
                }));
            }
            if (!string.IsNullOrEmpty(aliasAvwUrl))
            {
                tasks.Add(Task.Run(() =>
                {
                    try { aliasAvwHtml = HttpGet(aliasAvwUrl, "", 6500, ct); }
                    catch { }
                }));
            }

            Task.WaitAll(tasks.ToArray());
            ct.ThrowIfCancellationRequested();

            // Source 1: DMM Official DVD Catalog (parse current/latest stage name first so newer works win truncation)
            if (aliasIsNewer && !string.IsNullOrEmpty(aliasDmmHtml))
            {
                ParseDmmCatalogHtml(aliasDmmHtml, false, actress, queryName, seenSet, favSet, cfg, byCode);
                ParseDmmCatalogHtml(dmmHtml, false, actress, queryName, seenSet, favSet, cfg, byCode);
            }
            else
            {
                ParseDmmCatalogHtml(dmmHtml, false, actress, queryName, seenSet, favSet, cfg, byCode);
                if (!string.IsNullOrEmpty(aliasDmmHtml))
                    ParseDmmCatalogHtml(aliasDmmHtml, false, actress, queryName, seenSet, favSet, cfg, byCode);
            }

            // Source 2: FANZA Digital Videoa (catches digital-first & digital-exclusive releases)
            ParseDmmCatalogHtml(digitalHtml, true, actress, queryName, seenSet, favSet, cfg, byCode);

            // Source 3: AV-Wiki (parse current/latest stage name first so latest releases like SNOS-377/371 aren't truncated behind older alias works)
            if (aliasIsNewer && !string.IsNullOrEmpty(aliasAvwHtml))
            {
                ParseAvWikiCatalogHtml(aliasAvwHtml, aliasAvwUrl, actress, queryName, seenSet, favSet, cfg, byCode);
                ParseAvWikiCatalogHtml(avwHtml, avwUrl, actress, queryName, seenSet, favSet, cfg, byCode);
            }
            else
            {
                ParseAvWikiCatalogHtml(avwHtml, avwUrl, actress, queryName, seenSet, favSet, cfg, byCode);
                if (!string.IsNullOrEmpty(aliasAvwHtml))
                    ParseAvWikiCatalogHtml(aliasAvwHtml, aliasAvwUrl, actress, queryName, seenSet, favSet, cfg, byCode);
            }

            // 3-tier priority (0=Regular AV, 1=VR/Gravure Image DVD, 2=Compilation/Best/Reprint),
            // preserving DMM sort=date insertion order for released items (DMM omits 発売日 once released!)
            var orderedList = byCode.Values.ToList();
            var idxMap = new Dictionary<VideoItem, int>();
            for (int i = 0; i < orderedList.Count; i++) idxMap[orderedList[i]] = i;

            return orderedList
                .OrderBy(x => GetCatalogPriorityTier(x))
                .ThenBy(x => x.Source != null && x.Source.IndexOf("DMM", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1)
                .ThenByDescending(x => GetUpcomingPriorityKey(x.ReleaseDate, x.StatusTag))
                .ThenBy(x => idxMap[x])
                .Take(cfg.maxPerActress)
                .ToList();
        }

        static readonly Regex RxActressCompilation = new Regex(
            @"(総集編|オムニバス|詰め合わせ|オールスター|プレコレ|廉価版|復刻版?|特選アウトレット|アウトレット|作品集|厳選セレクト|ロイヤルベスト|ザ・ベスト|THE\s+BEST|(?<![A-Za-z])BEST\s*(?:\d|版|SELECTION|COLLECTION|OF|(?![-\sA-Za-z]*(?:MATCH|FRIEND|PARTNER|BODY|SHOT|COUPLE)))|ベスト(?:ヒッツ|テクニック|\d|版|選|セレクション|コレクション|アルバム|盤|\s*$|\s*[！!】\)])|コンプリート(?:BEST|ベスト|BOX|ボックス|版|総集編|コレクション|\d+時間|\d+作品)|\d{1,2}時間\d{1,2}分|\d{1,2}時間\s*(?:スペシャル|SP|BEST|ベスト|総集編|BOX|コンプリート|コレクション|収録|vol|\d枚組|超|\s*$|\s*[！!】\)])|(?:240|300|360|480|600|720)分|\d{2,}タイトル|合計\d{2,}回|\d{2,}名|複数|\d{2,}人|[3-9]\d本番|\d{3,}本番|150発)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly Regex RxVrCode = new Regex(@"^[A-Z0-9]*VR[A-Z0-9]*-\d+$", RegexOptions.Compiled);

        static readonly string[] CompilationCodePrefixes = new[]
        {
            "OFJE-", "MIZD-", "PPBD-", "KIBD-", "IDBD-", "ONED-", "PBD-", "BBTU-",
            "JUSD-", "DAZD-", "CJOB-", "KWBD-", "FCDSS-", "RVG-",
            "IPOK-", "BMW-", "HMIX-", "RROY-", "ATKD-", "KRBV-"
        };

        static readonly string[] GravureImageCodePrefixes = new[]
        {
            "OAE-", "FWAY-", "REBD-", "REBDB-", "MARR-", "MARN-",
            "MBR-", "MMR-", "LCDV-", "ENFD-", "TSDS-", "BMD-", "MMRAA-", "SBVD-"
        };

        // 0 = Regular AV, 1 = VR / Gravure Image Video (rarely on Jable), 2 = Compilation / Best / Reprint
        static int GetCatalogPriorityTier(VideoItem it)
        {
            if (it == null) return 2;
            string code = (it.Code ?? "").Trim().ToUpperInvariant();
            string t = it.Title ?? "";

            for (int i = 0; i < CompilationCodePrefixes.Length; i++)
                if (code.StartsWith(CompilationCodePrefixes[i], StringComparison.Ordinal)) return 2;
            if (RxActressCompilation.IsMatch(t)) return 2;

            if (RxVrCode.IsMatch(code)
                || t.IndexOf("【VR】", StringComparison.OrdinalIgnoreCase) >= 0
                || t.IndexOf("8KVR", StringComparison.OrdinalIgnoreCase) >= 0
                || t.IndexOf("HQVR", StringComparison.OrdinalIgnoreCase) >= 0
                || t.IndexOf("ハイクオリティVR", StringComparison.OrdinalIgnoreCase) >= 0)
                return 1;

            for (int i = 0; i < GravureImageCodePrefixes.Length; i++)
                if (code.StartsWith(GravureImageCodePrefixes[i], StringComparison.Ordinal)) return 1;
            if (t.IndexOf("イメージビデオ", StringComparison.Ordinal) >= 0
                || t.IndexOf("グラビアDVD", StringComparison.OrdinalIgnoreCase) >= 0)
                return 1;

            return 0;
        }

        static int GetUpcomingPriorityKey(string releaseDate, string statusTag)
        {
            if (string.Equals(releaseDate, "最新发售", StringComparison.Ordinal)) return 99999999;
            if (string.IsNullOrWhiteSpace(releaseDate)) return 0;
            DateTime dt;
            if (DateTime.TryParseExact(releaseDate.Trim(), "yyyy/MM/dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
            {
                // Only bubble up upcoming/preorder dates (>= Today); released items keep DMM sort=date order!
                if (dt.Date >= DateTime.Today || string.Equals(statusTag, "预约", StringComparison.Ordinal))
                    return dt.Year * 10000 + dt.Month * 100 + dt.Day;
            }
            return 0;
        }

        public static List<VideoItem> FetchAll(
            WatchlistData wl,
            PushConfig cfg,
            CancellationToken ct,
            Action<int, int, string> onProgress,
            Action<string> log)
        {
            var seenSet = new HashSet<string>(wl.seenVideoCodes ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            var favSet = new HashSet<string>(wl.favoriteCodes ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            var all = new List<VideoItem>();
            var lockObj = new object();
            int done = 0;
            int total = wl.top20.Count;

            using (var sem = new SemaphoreSlim(6))
            {
                var tasks = wl.top20.Select(actress => Task.Run(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    try { sem.Wait(ct); }
                    catch (OperationCanceledException) { return; }

                    try
                    {
                        if (ct.IsCancellationRequested) return;
                        var items = FetchForActress(actress, seenSet, favSet, cfg, ct, log);
                        lock (lockObj)
                        {
                            all.AddRange(items);
                            done++;
                            if (onProgress != null) onProgress(done, total, actress.name);
                        }
                    }
                    catch (OperationCanceledException) { }
                    finally
                    {
                        sem.Release();
                    }
                })).ToArray();

                Task.WaitAll(tasks);
            }
            ct.ThrowIfCancellationRequested();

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
                .ThenByDescending(x => GetReleaseDateSortKey(x.ReleaseDate))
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
                DateTime minDate = today.AddDays(-185);
                DateTime maxDate = includeUpcoming ? today.AddDays(45) : today.AddDays(1);
                return dt >= minDate && dt <= maxDate;
            }
            return isNewBadge || (isReserve && includeUpcoming);
        }

        static string ExtractRookieActressName(string sublinkHtml, string sublinkText)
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
            new ActressInfo { rank = 2, name = "一宫琉衣", jpName = "一宮るい", modelUrl = "-" }
        };

        public static List<VideoItem> FetchRookies(
            WatchlistData wl,
            PushConfig cfg,
            CancellationToken ct,
            Action<int, int, string> onProgress,
            Action<string> log)
        {
            var seenSet = new HashSet<string>(wl != null && wl.seenVideoCodes != null ? wl.seenVideoCodes : new List<string>(), StringComparer.OrdinalIgnoreCase);
            var favSet = new HashSet<string>(wl != null && wl.favoriteCodes != null ? wl.favoriteCodes : new List<string>(), StringComparer.OrdinalIgnoreCase);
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
                    if (!ct.IsCancellationRequested)
                        featuredResults[idx] = FetchForActress(a, seenSet, favSet, featuredCfg, ct, log);
                    else
                        featuredResults[idx] = new List<VideoItem>();
                }
                catch (OperationCanceledException)
                {
                    featuredResults[idx] = new List<VideoItem>();
                }
                catch (Exception ex)
                {
                    if (log != null) log(string.Format("[实力新人/{0}] 检索失败: {1}", a.name, ex.Message));
                    featuredResults[idx] = new List<VideoItem>();
                }
                int d = Interlocked.Increment(ref doneSteps);
                if (onProgress != null && !ct.IsCancellationRequested) onProgress(d, totalSteps, a.name);
            })).ToArray();
            Task.WaitAll(featuredTasks);
            ct.ThrowIfCancellationRequested();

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

            var htmlPages = new string[dmmSources.Length];
            using (var sem = new SemaphoreSlim(4))
            {
                var pageTasks = Enumerable.Range(0, dmmSources.Length).Select(idx => Task.Run(() =>
                {
                    if (ct.IsCancellationRequested) { htmlPages[idx] = ""; return; }
                    try { sem.Wait(ct); }
                    catch (OperationCanceledException) { htmlPages[idx] = ""; return; }
                    try
                    {
                        htmlPages[idx] = HttpGet(dmmSources[idx].Url, "age_check_done=1", 9000, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        htmlPages[idx] = "";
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
                        if (onProgress != null && !ct.IsCancellationRequested) onProgress(d, totalSteps, dmmSources[idx].Name);
                    }
                })).ToArray();
                Task.WaitAll(pageTasks);
            }
            ct.ThrowIfCancellationRequested();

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

                    string actressName = ExtractRookieActressName(subHtml, sublink);
                    if (actressName == "潜力新人" && !RxRookieCue.IsMatch(title ?? ""))
                        continue;

                    string cover = "";
                    var imgM = RxImgSrc.Match(li);
                    if (imgM.Success)
                    {
                        cover = imgM.Groups[1].Value;
                        if (cover.StartsWith("//")) cover = "https:" + cover;
                    }

                    bool isLimitedDup = IsLimitedOrBonusCid(rawCid);
                    if (byCode.ContainsKey(code))
                    {
                        if (!isLimitedDup)
                        {
                            if (!string.IsNullOrEmpty(title)) byCode[code].Title = title;
                            if (!string.IsNullOrEmpty(relDate)) byCode[code].ReleaseDate = relDate;
                            if (!string.IsNullOrEmpty(cover)) byCode[code].CoverUrl = cover;
                            if (actressName != "潜力新人" && byCode[code].ActressName == "潜力新人")
                            {
                                byCode[code].ActressName = actressName;
                                byCode[code].ActressJpName = actressName;
                            }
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
                        IsNew = !seenSet.Contains(code),
                        IsFavorite = favSet.Contains(code)
                    };
                }
            }

            if (byCode.Count < 25 && !ct.IsCancellationRequested)
            {
                try
                {
                    string avwUrl = "https://av-wiki.net/?s=" + encRookie;
                    string avwHtml = HttpGet(avwUrl, "", 8000, ct);
                    if (!string.IsNullOrEmpty(avwHtml))
                    {
                        foreach (Match artM in RxAvWikiArticle.Matches(avwHtml))
                        {
                            if (byCode.Count >= maxRookies) break;
                            string art = artM.Value;

                            var codeM = RxAvWikiCode.Match(art);
                            if (!codeM.Success) continue;
                            string code = codeM.Groups[1].Value.Trim().ToUpperInvariant();
                            if (!RxValidVideoCode.IsMatch(code)) continue;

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
                            if (dsM.Success) cover = CoverImageCache.NormalizeCoverUrl(dsM.Groups[1].Value);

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
                                IsNew = !seenSet.Contains(code),
                                IsFavorite = favSet.Contains(code)
                            };
                        }
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    if (log != null) log("[实力新人/AV-Wiki] 检索失败: " + ex.Message);
                }
            }

            ct.ThrowIfCancellationRequested();
            Interlocked.Increment(ref doneSteps);
            if (onProgress != null) onProgress(totalSteps, totalSteps, "实力新人汇总");

            return byCode.Values
                .OrderByDescending(x => x.IsNew)
                .ThenBy(x => x.ActressRank)
                .ThenByDescending(x => GetReleaseDateSortKey(x.ReleaseDate))
                .ToList();
        }
    }
}
