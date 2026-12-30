using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace JableTop20Tracker
{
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

        public static string TranslateToZhCn(string text, CancellationToken ct, Action<string> log)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            string clean = Regex.Replace(text.Trim(), @"\r\n|\r", "\n");

            if (!ContainsJapaneseKana(clean) && ContainsCjk(clean))
                return ToSimplifiedChinese(clean);

            var chunks = SplitChunks(clean, 550);
            var outSb = new StringBuilder();
            foreach (var chunk in chunks)
            {
                if (ct.IsCancellationRequested) break;
                if (string.IsNullOrWhiteSpace(chunk)) continue;
                string translated = TranslateChunkGoogle(chunk, ct, log);
                if (string.IsNullOrWhiteSpace(translated) && !ct.IsCancellationRequested)
                    translated = TranslateChunkMyMemory(chunk, ct, log);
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
                int searchWindow = Math.Min(maxLen, 220);
                int cut = text.LastIndexOfAny(new[] { '\n', '。', '！', '？', '.', '!', '?' }, pos + maxLen, searchWindow);
                if (cut <= pos) cut = pos + maxLen;
                else cut++;
                list.Add(text.Substring(pos, cut - pos));
                pos = cut;
            }
            return list;
        }

        static string TranslateChunkGoogle(string chunk, CancellationToken ct, Action<string> log)
        {
            try
            {
                string json;
                string host;
                int sc;
                if (chunk.Length <= 260)
                {
                    string url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=zh-CN&dt=t&q=" + Uri.EscapeDataString(chunk);
                    json = HttpHelper.GetWithMeta(url, "", 6000, ct, out host, out sc, null, null, 1);
                }
                else
                {
                    // Use POST form body for longer batches/synopses to avoid HTTP 414 URI Too Long
                    string url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=zh-CN&dt=t";
                    string formBody = "q=" + Uri.EscapeDataString(chunk);
                    json = HttpHelper.PostFormWithMeta(url, formBody, "", 6500, ct, out host, out sc, 1);
                }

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
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception ex)
            {
                if (log != null) log("Google 翻译失败: " + ex.Message);
                return null;
            }
        }

        static string TranslateChunkMyMemory(string chunk, CancellationToken ct, Action<string> log)
        {
            try
            {
                // Split into <= 380-char sub-chunks so nothing is truncated
                var subChunks = SplitChunks(chunk, 380);
                var sb = new StringBuilder();
                var js = new JavaScriptSerializer();

                foreach (var sub in subChunks)
                {
                    if (ct.IsCancellationRequested) break;
                    if (string.IsNullOrWhiteSpace(sub)) continue;
                    string url = "https://api.mymemory.translated.net/get?q=" + Uri.EscapeDataString(sub) + "&langpair=ja|zh-CN";
                    string json = Fetcher.HttpGet(url, "", 6000, ct);
                    if (string.IsNullOrWhiteSpace(json)) return null;

                    var root = js.DeserializeObject(json) as Dictionary<string, object>;
                    if (root == null || !root.ContainsKey("responseData")) return null;
                    var rd = root["responseData"] as Dictionary<string, object>;
                    if (rd == null || !rd.ContainsKey("translatedText")) return null;
                    string txt = Convert.ToString(rd["translatedText"]);
                    if (string.IsNullOrWhiteSpace(txt) || txt.IndexOf("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase) >= 0)
                        return null;
                    if (sb.Length > 0) sb.Append("\n");
                    sb.Append(txt.Trim());
                }
                return sb.Length > 0 ? sb.ToString() : null;
            }
            catch (OperationCanceledException)
            {
                return null;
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
        static readonly Regex RxMetaTag = new Regex(@"<meta\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxMetaNameDesc = new Regex(@"\bname\s*=\s*[""']description[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxMetaContent = new Regex(@"\bcontent\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxDmmStudio = new Regex(@"メーカー[：:]\s*</td>\s*<td[^>]*>([\s\S]*?)</td>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxDmmDuration = new Regex(@"収録時間[：:]\s*</td>\s*<td[^>]*>([\s\S]*?)</td>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RxBr = new Regex(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static string ExtractMetaDescription(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            foreach (Match m in RxMetaTag.Matches(html))
            {
                string tag = m.Value;
                if (!RxMetaNameDesc.IsMatch(tag)) continue;
                var cm = RxMetaContent.Match(tag);
                if (cm.Success) return cm.Groups[1].Value;
            }
            return "";
        }

        static void FetchDmmDetailInfo(string detailUrl, CancellationToken ct, out string synopsisJp, out string studio, out string duration, Action<string> log)
        {
            synopsisJp = "";
            studio = "";
            duration = "";
            if (string.IsNullOrWhiteSpace(detailUrl)) return;
            bool isDmmDetail = detailUrl.IndexOf("dmm.co.jp/mono/dvd/-/detail/", StringComparison.OrdinalIgnoreCase) >= 0
                || detailUrl.IndexOf("dmm.co.jp/digital/videoa/-/detail/", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isDmmDetail) return;

            try
            {
                string html = Fetcher.HttpGet(detailUrl, "age_check_done=1", 6500, ct);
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
                    raw = ExtractMetaDescription(html);
                }

                if (!string.IsNullOrWhiteSpace(raw))
                {
                    raw = Regex.Replace(raw, @"<p\b[^>]*class=""[^""]*caution[^""]*""[^>]*>[\s\S]*?</p>", "", RegexOptions.IgnoreCase);
                    raw = RxBr.Replace(raw, "\n");
                    raw = Regex.Replace(raw, @"<[^>]+>", " ");
                    raw = WebUtility.HtmlDecode(raw);
                    raw = Regex.Replace(raw, @"[ \t]+", " ");
                    raw = Regex.Replace(raw, @"\n\s*\n+", "\n").Trim();
                    raw = Regex.Replace(raw, @"^【FANZA\(ファンザ\)】[^\n。]*?(?:DVD|動画)詳細ページ[。\s]*", "", RegexOptions.IgnoreCase).Trim();
                    raw = Regex.Replace(raw, @"※\s*配信方法によって収録内容が異なる場合があります[。\s]*", "").Trim();
                    if (raw.Length > 900) raw = raw.Substring(0, 900) + "...";
                    synopsisJp = raw;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (log != null) log("获取 DMM 影片简介失败: " + ex.Message);
            }
        }

        public static void BatchTranslateTitles(List<VideoItem> items, CancellationToken ct, Action<string> log)
        {
            if (items == null || items.Count == 0) return;
            var needApi = new List<VideoItem>();

            foreach (var it in items)
            {
                if (ct.IsCancellationRequested) break;
                if (!string.IsNullOrWhiteSpace(it.TitleZh)) continue;
                var cache = VideoCacheStore.Get(it.Code);
                if (cache != null && !string.IsNullOrWhiteSpace(cache.titleZh))
                {
                    it.TitleZh = cache.titleZh;
                    continue;
                }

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

            if (needApi.Count == 0 || ct.IsCancellationRequested)
            {
                VideoCacheStore.Save();
                return;
            }

            var batches = new List<List<VideoItem>>();
            const int batchSize = 6;
            for (int i = 0; i < needApi.Count; i += batchSize)
                batches.Add(needApi.Skip(i).Take(batchSize).ToList());

            using (var sem = new SemaphoreSlim(4))
            {
                var tasks = batches.Select(batch => Task.Run(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    try { sem.Wait(ct); }
                    catch (OperationCanceledException) { return; }

                    try
                    {
                        if (ct.IsCancellationRequested) return;
                        var lines = batch.Select(x => Regex.Replace((!string.IsNullOrWhiteSpace(x.Title) ? x.Title : (x.JableTitle ?? "")), @"[\r\n]+", " ").Trim()).ToList();
                        string joined = string.Join("\n", lines);
                        string translated = Translator.TranslateToZhCn(joined, ct, log);
                        if (ct.IsCancellationRequested) return;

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
                            for (int i = 0; i < batch.Count; i++)
                            {
                                if (ct.IsCancellationRequested) break;
                                string t = Translator.TranslateToZhCn(lines[i], ct, log);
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
            }
            VideoCacheStore.Save();
        }

        static void SaveTitleToCache(VideoItem item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.TitleZh)) return;
            var cache = VideoCacheStore.Get(item.Code) ?? new VideoCacheEntry { code = item.Code };
            cache.titleZh = item.TitleZh;
            VideoCacheStore.Set(item.Code, cache);
        }

        public static void EnrichAndTranslateSingle(VideoItem item, bool forceRefresh, CancellationToken ct, Action<string> log)
        {
            if (item == null || ct.IsCancellationRequested) return;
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

            if (forceRefresh || string.IsNullOrWhiteSpace(item.IntroJp))
            {
                string syn, stu, dur;
                FetchDmmDetailInfo(item.DetailUrl, ct, out syn, out stu, out dur, log);
                if (ct.IsCancellationRequested) return;
                if (!string.IsNullOrWhiteSpace(syn)) item.IntroJp = syn;
                if (!string.IsNullOrWhiteSpace(stu)) item.Studio = stu;
                if (!string.IsNullOrWhiteSpace(dur)) item.Duration = dur;
            }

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
                titleZh = Translator.TranslateToZhCn(srcTitle, ct, log);
            }
            if (ct.IsCancellationRequested) return;
            item.TitleZh = titleZh;

            string introBody = "";
            if (!string.IsNullOrWhiteSpace(item.IntroJp) && item.IntroJp.Length >= 12)
            {
                introBody = Translator.TranslateToZhCn(item.IntroJp, ct, log);
            }
            else if (!string.IsNullOrWhiteSpace(item.JableSnippet) && item.JableSnippet.Length >= 10)
            {
                introBody = Translator.TranslateToZhCn(item.JableSnippet, ct, log);
            }
            if (ct.IsCancellationRequested) return;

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

            cache.titleZh = item.TitleZh;
            cache.introZh = item.IntroZh;
            if (!string.IsNullOrWhiteSpace(item.IntroJp)) cache.introJp = item.IntroJp;
            if (!string.IsNullOrWhiteSpace(item.Studio)) cache.studio = item.Studio;
            if (!string.IsNullOrWhiteSpace(item.Duration)) cache.duration = item.Duration;
            VideoCacheStore.Set(item.Code, cache);
        }

        public static void EnrichAndTranslateAll(
            List<VideoItem> items,
            bool onlyMatched,
            bool translateEnabled,
            CancellationToken ct,
            Action<int, int, string> onProgress,
            Action<string> log)
        {
            if (items == null || items.Count == 0 || !translateEnabled) return;
            var targets = onlyMatched ? items.Where(x => x.JableMatched).ToList() : items.ToList();
            if (targets.Count == 0) return;

            int total = targets.Count;
            int done = 0;
            var lockObj = new object();

            using (var sem = new SemaphoreSlim(4))
            {
                var tasks = targets.Select(it => Task.Run(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    try { sem.Wait(ct); }
                    catch (OperationCanceledException) { return; }

                    try
                    {
                        if (ct.IsCancellationRequested) return;
                        EnrichAndTranslateSingle(it, false, ct, log);
                        lock (lockObj)
                        {
                            done++;
                            if (onProgress != null && !ct.IsCancellationRequested) onProgress(done, total, it.Code);
                        }
                    }
                    finally
                    {
                        sem.Release();
                    }
                })).ToArray();

                Task.WaitAll(tasks);
            }
            VideoCacheStore.Save();
        }
    }
}
