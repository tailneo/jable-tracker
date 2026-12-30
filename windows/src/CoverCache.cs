using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace JableTop20Tracker
{
    static class CoverImageCache
    {
        const int MaxMemoryCovers = 120;
        const long MaxDiskBytes = 100L * 1024 * 1024;    // 100 MB cap
        const long TargetDiskBytes = 85L * 1024 * 1024;  // Trim down to 85 MB when over cap

        static readonly object CacheLock = new object();
        static readonly object DiskLock = new object();
        static readonly Dictionary<string, byte[]> BytesCache = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        static readonly Queue<string> CacheOrder = new Queue<string>();
        static int diskWriteCounter = 0;

        static readonly Regex RxDmmSmallEnd = new Regex(@"(p[st])(\.jpg)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxAwsPicsDig = new Regex(@"^https?://awsimgsrc\.dmm\.co\.jp/pics_dig/", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxAwsPicsMono = new Regex(@"^https?://awsimgsrc\.dmm\.co\.jp/pics_mono/", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxDetailCid = new Regex(@"cid=([a-z0-9_]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxCoverPathCid = new Regex(@"/(?:digital/video|mono/movie/adult|digital/amateur)/([a-z0-9_]+)/", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxCodeParts = new Regex(@"^([A-Z]{2,6})-(\d{2,5})$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxSafeFileName = new Regex(@"^[A-Za-z0-9_-]{3,40}$", RegexOptions.Compiled);

        public static string CoversDir
        {
            get { return Path.Combine(Program.BaseDir, "covers"); }
        }

        public static bool IsPlaceholderCoverUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return true;
            string low = url.ToLowerInvariant();
            return low.Contains("no-img")
                || low.Contains("no_img")
                || low.Contains("now_printing")
                || low.Contains("avwiki_logo");
        }

        /// <summary>
        /// Normalizes scraped cover URLs (especially AV-Wiki awsimgsrc.dmm.co.jp?f=webp)
        /// into reliable pics.dmm.co.jp HD JPEG URLs.
        /// </summary>
        public static string NormalizeCoverUrl(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string u = raw.Trim();
            if (u.StartsWith("//")) u = "https:" + u;
            else if (u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) u = "https://" + u.Substring(7);
            if (IsPlaceholderCoverUrl(u)) return "";

            int qIdx = u.IndexOf('?');
            string noQuery = qIdx >= 0 ? u.Substring(0, qIdx) : u;

            if (RxAwsPicsDig.IsMatch(noQuery))
            {
                string rewritten = RxAwsPicsDig.Replace(noQuery, "https://pics.dmm.co.jp/");
                return RxDmmSmallEnd.Replace(rewritten, "pl$2");
            }
            if (RxAwsPicsMono.IsMatch(noQuery))
            {
                string rewritten = RxAwsPicsMono.Replace(noQuery, "https://pics.dmm.co.jp/mono/");
                return RxDmmSmallEnd.Replace(rewritten, "pl$2");
            }
            if (noQuery.IndexOf("dmm.co.jp", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return noQuery;
            }
            return u;
        }

        public static List<string> BuildCandidateUrls(VideoItem it)
        {
            var list = new List<string>();
            if (it == null) return list;

            string raw = (it.CoverUrl ?? "").Trim();
            if (raw.StartsWith("//")) raw = "https:" + raw;
            else if (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) raw = "https://" + raw.Substring(7);

            string rawFallback = "";
            if (Program.IsSafeHttpUrl(raw) && !IsPlaceholderCoverUrl(raw))
            {
                int qIdx = raw.IndexOf('?');
                string noQuery = qIdx >= 0 ? raw.Substring(0, qIdx) : raw;
                bool isAws = noQuery.IndexOf("awsimgsrc.dmm.co.jp", StringComparison.OrdinalIgnoreCase) >= 0;

                if (RxAwsPicsDig.IsMatch(noQuery))
                {
                    string picsUrl = RxAwsPicsDig.Replace(noQuery, "https://pics.dmm.co.jp/");
                    AddDmmVariants(list, picsUrl);
                }
                else if (RxAwsPicsMono.IsMatch(noQuery))
                {
                    string picsUrl = RxAwsPicsMono.Replace(noQuery, "https://pics.dmm.co.jp/mono/");
                    AddDmmVariants(list, picsUrl);
                }
                else if (noQuery.IndexOf("dmm.co.jp", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    AddDmmVariants(list, noQuery);
                }
                else
                {
                    AddUnique(list, raw);
                }

                // Keep original URL only as last fallback (never try blocked awsimgsrc before pics.dmm.co.jp)
                if (!isAws && !list.Contains(raw))
                    rawFallback = raw;
            }

            // Extract CID from DetailUrl
            string detailCid = null;
            bool detailIsDigital = false;
            if (!string.IsNullOrWhiteSpace(it.DetailUrl))
            {
                var m = RxDetailCid.Match(it.DetailUrl);
                if (m.Success)
                {
                    detailCid = m.Groups[1].Value.Trim().ToLowerInvariant();
                    detailIsDigital = it.DetailUrl.IndexOf("/digital/videoa/", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }

            // Also extract CID from CoverUrl path (e.g. AV-Wiki covers have /digital/video/<cid>/)
            string coverCid = null;
            bool coverIsDigital = false;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var cm = RxCoverPathCid.Match(raw);
                if (cm.Success)
                {
                    coverCid = cm.Groups[1].Value.Trim().ToLowerInvariant();
                    coverIsDigital = raw.IndexOf("/digital/", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }

            if (!string.IsNullOrEmpty(detailCid))
                AddCidCandidates(list, detailCid, detailIsDigital);
            if (!string.IsNullOrEmpty(coverCid) && !string.Equals(coverCid, detailCid, StringComparison.OrdinalIgnoreCase))
                AddCidCandidates(list, coverCid, coverIsDigital);

            // Last-resort CID derivation from video code (e.g. SNOS-525 -> snos00525 / snos525)
            if (!string.IsNullOrWhiteSpace(it.Code))
            {
                var mc = RxCodeParts.Match(it.Code.Trim().ToUpperInvariant());
                if (mc.Success)
                {
                    string pfx = mc.Groups[1].Value.ToLowerInvariant();
                    string numStr = mc.Groups[2].Value;
                    int numVal;
                    if (int.TryParse(numStr, out numVal))
                    {
                        string pad5 = pfx + numVal.ToString("D5");
                        string pad3 = pfx + numVal.ToString("D3");
                        AddCidCandidates(list, pad5, true);
                        if (!string.Equals(pad3, pad5, StringComparison.OrdinalIgnoreCase))
                            AddCidCandidates(list, pad3, false);
                    }
                }
            }

            if (!string.IsNullOrEmpty(rawFallback))
                AddUnique(list, rawFallback);

            return list;
        }

        static void AddDmmVariants(List<string> list, string cleanDmmUrl)
        {
            if (string.IsNullOrWhiteSpace(cleanDmmUrl)) return;
            if (RxDmmSmallEnd.IsMatch(cleanDmmUrl))
            {
                AddUnique(list, RxDmmSmallEnd.Replace(cleanDmmUrl, "pl$2"));
                AddUnique(list, RxDmmSmallEnd.Replace(cleanDmmUrl, "ps$2"));
                AddUnique(list, cleanDmmUrl);
            }
            else
            {
                AddUnique(list, cleanDmmUrl);
            }
        }

        static void AddCidCandidates(List<string> list, string cid, bool preferDigital)
        {
            if (string.IsNullOrWhiteSpace(cid)) return;
            string digPl = "https://pics.dmm.co.jp/digital/video/" + cid + "/" + cid + "pl.jpg";
            string digPs = "https://pics.dmm.co.jp/digital/video/" + cid + "/" + cid + "ps.jpg";
            string dvdPl = "https://pics.dmm.co.jp/mono/movie/adult/" + cid + "/" + cid + "pl.jpg";
            string dvdPs = "https://pics.dmm.co.jp/mono/movie/adult/" + cid + "/" + cid + "ps.jpg";

            if (preferDigital)
            {
                AddUnique(list, digPl);
                AddUnique(list, dvdPl);
                AddUnique(list, digPs);
                AddUnique(list, dvdPs);
            }
            else
            {
                AddUnique(list, dvdPl);
                AddUnique(list, digPl);
                AddUnique(list, dvdPs);
                AddUnique(list, digPs);
            }
        }

        static void AddUnique(List<string> list, string url)
        {
            if (!string.IsNullOrWhiteSpace(url) && !list.Contains(url)) list.Add(url);
        }

        static string GetDiskPath(string cacheKey)
        {
            if (string.IsNullOrWhiteSpace(cacheKey)) return null;
            string clean = cacheKey.Trim().ToUpperInvariant();
            if (RxSafeFileName.IsMatch(clean))
            {
                return Path.Combine(CoversDir, clean + ".img");
            }
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(clean));
                var sb = new StringBuilder(24);
                for (int i = 0; i < 12; i++) sb.Append(hash[i].ToString("x2"));
                return Path.Combine(CoversDir, "h_" + sb.ToString() + ".img");
            }
        }

        public static bool TryGetCached(string key, out byte[] data)
        {
            data = null;
            if (string.IsNullOrWhiteSpace(key)) return false;

            lock (CacheLock)
            {
                if (BytesCache.TryGetValue(key, out data) && data != null && data.Length > 0)
                    return true;
            }

            // Check persistent disk cache
            try
            {
                string diskPath = GetDiskPath(key);
                if (!string.IsNullOrEmpty(diskPath) && File.Exists(diskPath))
                {
                    byte[] bytes = File.ReadAllBytes(diskPath);
                    if (LooksLikeValidImageHeader(bytes))
                    {
                        try { File.SetLastAccessTimeUtc(diskPath, DateTime.UtcNow); } catch { }
                        PutMemory(key, bytes);
                        data = bytes;
                        return true;
                    }
                    else
                    {
                        try { File.Delete(diskPath); } catch { }
                    }
                }
            }
            catch { }

            data = null;
            return false;
        }

        static void PutMemory(string key, byte[] bytes)
        {
            if (string.IsNullOrWhiteSpace(key) || bytes == null || bytes.Length == 0) return;
            lock (CacheLock)
            {
                if (!BytesCache.ContainsKey(key))
                {
                    if (CacheOrder.Count >= MaxMemoryCovers)
                    {
                        string oldest = CacheOrder.Dequeue();
                        BytesCache.Remove(oldest);
                    }
                    CacheOrder.Enqueue(key);
                }
                BytesCache[key] = bytes;
            }
        }

        static void SaveToDisk(string key, byte[] bytes)
        {
            if (string.IsNullOrWhiteSpace(key) || bytes == null || bytes.Length < 64) return;
            try
            {
                string path = GetDiskPath(key);
                if (string.IsNullOrEmpty(path)) return;
                lock (DiskLock)
                {
                    if (!Directory.Exists(CoversDir)) Directory.CreateDirectory(CoversDir);
                    string tmp = path + ".tmp";
                    File.WriteAllBytes(tmp, bytes);
                    try
                    {
                        if (File.Exists(path)) File.Replace(tmp, path, null, true);
                        else File.Move(tmp, path);
                    }
                    catch
                    {
                        File.Copy(tmp, path, true);
                        try { File.Delete(tmp); } catch { }
                    }
                    diskWriteCounter++;
                    if (diskWriteCounter % 10 == 0)
                    {
                        PruneDiskCacheLocked();
                    }
                }
            }
            catch { }
        }

        static void PruneDiskCacheLocked()
        {
            try
            {
                if (!Directory.Exists(CoversDir)) return;
                var files = new DirectoryInfo(CoversDir).GetFiles("*.img");
                long total = 0;
                for (int i = 0; i < files.Length; i++) total += files[i].Length;
                if (total <= MaxDiskBytes) return;

                foreach (var fi in files.OrderBy(f => f.LastAccessTimeUtc).ThenBy(f => f.LastWriteTimeUtc))
                {
                    if (total <= TargetDiskBytes) break;
                    long len = fi.Length;
                    try
                    {
                        fi.Delete();
                        total -= len;
                    }
                    catch { }
                }
            }
            catch { }
        }

        public static void GetDiskCacheStats(out int fileCount, out long totalBytes)
        {
            fileCount = 0;
            totalBytes = 0L;
            try
            {
                if (!Directory.Exists(CoversDir)) return;
                var files = new DirectoryInfo(CoversDir).GetFiles("*.img");
                fileCount = files.Length;
                for (int i = 0; i < files.Length; i++) totalBytes += files[i].Length;
            }
            catch { }
        }

        public static int ClearDiskCache()
        {
            lock (CacheLock)
            {
                BytesCache.Clear();
                CacheOrder.Clear();
            }
            int removed = 0;
            lock (DiskLock)
            {
                try
                {
                    if (Directory.Exists(CoversDir))
                    {
                        var files = new DirectoryInfo(CoversDir).GetFiles();
                        foreach (var fi in files)
                        {
                            try { fi.Delete(); removed++; }
                            catch { }
                        }
                    }
                }
                catch { }
            }
            return removed;
        }

        public static bool LooksLikeValidImageHeader(byte[] data)
        {
            if (data == null || data.Length < 64) return false;
            // JPEG: FF D8 FF
            if (data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF) return true;
            // PNG: 89 50 4E 47
            if (data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47) return true;
            // GIF: 47 49 46 38
            if (data[0] == 0x47 && data[1] == 0x49 && data[2] == 0x46 && data[3] == 0x38) return true;
            // BMP: 42 4D
            if (data[0] == 0x42 && data[1] == 0x4D) return true;
            return false;
        }

        // Single-decode fetch: avoids decoding a Bitmap just to discard it and decode again
        public static Bitmap FetchAndDecodeForVideo(VideoItem it, string cacheKey, out byte[] rawBytes)
        {
            rawBytes = null;
            byte[] cached;
            if (TryGetCached(cacheKey, out cached))
            {
                var cachedBmp = DecodeBitmap(cached);
                if (cachedBmp != null)
                {
                    rawBytes = cached;
                    return cachedBmp;
                }
            }

            var urls = BuildCandidateUrls(it);
            foreach (var url in urls)
            {
                byte[] bytes = DownloadImageBytes(url);
                if (!LooksLikeValidImageHeader(bytes)) continue;

                var bmp = DecodeBitmap(bytes);
                if (bmp != null && bmp.Width > 16 && bmp.Height > 16)
                {
                    if (!string.IsNullOrWhiteSpace(cacheKey))
                    {
                        PutMemory(cacheKey, bytes);
                        SaveToDisk(cacheKey, bytes);
                    }
                    rawBytes = bytes;
                    return bmp;
                }
                if (bmp != null) bmp.Dispose();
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

        static byte[] DownloadImageBytes(string url)
        {
            bool isAws = url.IndexOf("awsimgsrc.dmm.co.jp", StringComparison.OrdinalIgnoreCase) >= 0;
            int maxAttempts = isAws ? 1 : 2;
            int timeoutMs = isAws ? 4000 : 12000;

            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    HttpHelper.ApplyNetworkTuning(req);
                    req.Method = "GET";
                    req.Timeout = timeoutMs;
                    req.ReadWriteTimeout = timeoutMs;
                    req.KeepAlive = true;
                    req.ServicePoint.Expect100Continue = false;
                    req.UserAgent = HttpHelper.DefaultUserAgent;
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
                catch (WebException wex)
                {
                    bool retryable = false;
                    using (var r = wex.Response as HttpWebResponse)
                    {
                        if (r != null)
                        {
                            int sc = (int)r.StatusCode;
                            if (sc == 404 || sc == 403 || sc == 410) return null;
                            retryable = sc >= 500 || sc == 429 || sc == 408;
                        }
                        else
                        {
                            retryable = true;
                        }
                    }
                    if (retryable && attempt + 1 < maxAttempts)
                    {
                        Thread.Sleep(250);
                        continue;
                    }
                    return null;
                }
                catch
                {
                    return null;
                }
            }
            return null;
        }
    }
}
