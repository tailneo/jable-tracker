package com.aiforone.jabletracker;

import android.content.Context;
import android.text.Html;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.net.URLDecoder;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Iterator;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

import okhttp3.OkHttpClient;
import okhttp3.Request;
import okhttp3.Response;

/**
 * Verifies whether video codes are indexed on jable.tv via public search index
 * queries (site:jable.tv/videos/), resolving exact URLs (including -c, -c1, -ch,
 * -u suffixes) and extracting Jable titles and snippets with local disk caching.
 */
public class JableIndexVerifier {

    public interface ProgressCallback {
        void onProgress(int done, int total, String code);
    }

    public static class IndexRecord {
        public boolean verified;
        public String url = "";
        public String title = "";
        public String snippet = "";
        public boolean hasChineseSub;
        public long checkedAtMs;
    }

    private static final String CACHE_FILE = "jable_index_cache.json";
    private static final long TTL_VERIFIED_SUB_MS = 7L * 24 * 60 * 60 * 1000L;     // 7 days
    private static final long TTL_VERIFIED_BASE_MS = 3L * 24 * 60 * 60 * 1000L;    // 3 days
    private static final long TTL_UNVERIFIED_MS = 3L * 60 * 60 * 1000L;            // 3 hours
    private static final int MAX_CACHE_ENTRIES = 1500;

    private static final OkHttpClient HTTP = new OkHttpClient.Builder()
            .connectTimeout(10, TimeUnit.SECONDS)
            .readTimeout(12, TimeUnit.SECONDS)
            .followRedirects(true)
            .build();

    private static final String UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private static final Pattern RX_YAHOO_CARD = Pattern.compile(
            "<div\\s+class=\"sw-CardBase\"[\\s\\S]*?(?=<div\\s+class=\"sw-CardBase\"|<div\\s+class=\"Pagenation\"|$)",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_BING_CARD = Pattern.compile(
            "<li\\s+class=\"b_algo\"[\\s\\S]*?</li>",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_DDG_CARD = Pattern.compile(
            "<div\\s+class=\"result[\\s\"][\\s\\S]*?(?=<div\\s+class=\"result[\\s\"]|$)",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_JABLE_URL = Pattern.compile(
            "https?://(?:www\\.)?jable\\.tv/videos/([A-Za-z0-9_-]+)/?",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_JABLE_ENCODED_URL = Pattern.compile(
            "jable\\.tv%2[fF]videos%2[fF]([A-Za-z0-9_-]+)",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_H3 = Pattern.compile("<h3[^>]*>([\\s\\S]*?)</h3>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_H2 = Pattern.compile("<h2[^>]*>([\\s\\S]*?)</h2>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_YAHOO_SUM = Pattern.compile(
            "<p\\s+class=\"sw-Card__summary\"[^>]*>([\\s\\S]*?)</p>",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_P = Pattern.compile("<p[^>]*>([\\s\\S]*?)</p>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_HTML_TAG = Pattern.compile("<[^>]+>");

    private static final ConcurrentHashMap<String, IndexRecord> CACHE = new ConcurrentHashMap<>();
    private static final AtomicBoolean CACHE_LOADED = new AtomicBoolean(false);
    private static final Object DISK_LOCK = new Object();

    private static void ensureCacheLoaded(Context ctx) {
        if (ctx == null || CACHE_LOADED.get()) return;
        synchronized (DISK_LOCK) {
            if (CACHE_LOADED.get()) return;
            try {
                File f = new File(ctx.getFilesDir(), CACHE_FILE);
                if (f.exists()) {
                    String json = readFileText(f);
                    JSONObject root = new JSONObject(json);
                    Iterator<String> keys = root.keys();
                    while (keys.hasNext()) {
                        String code = keys.next();
                        JSONObject o = root.optJSONObject(code);
                        if (o == null) continue;
                        IndexRecord rec = new IndexRecord();
                        rec.verified = o.optBoolean("verified", false);
                        rec.url = o.optString("url", "");
                        rec.title = o.optString("title", "");
                        rec.snippet = o.optString("snippet", "");
                        rec.hasChineseSub = o.optBoolean("hasChineseSub", false);
                        rec.checkedAtMs = o.optLong("checkedAtMs", 0L);
                        CACHE.put(code.toUpperCase(Locale.US), rec);
                    }
                }
            } catch (Exception ignored) {
            } finally {
                CACHE_LOADED.set(true);
            }
        }
    }

    private static void persistCache(Context ctx) {
        if (ctx == null) return;
        synchronized (DISK_LOCK) {
            try {
                List<Map.Entry<String, IndexRecord>> entries = new ArrayList<>(CACHE.entrySet());
                if (entries.size() > MAX_CACHE_ENTRIES) {
                    entries.sort((a, b) -> Long.compare(b.getValue().checkedAtMs, a.getValue().checkedAtMs));
                    entries = entries.subList(0, MAX_CACHE_ENTRIES);
                }
                JSONObject root = new JSONObject();
                for (Map.Entry<String, IndexRecord> e : entries) {
                    IndexRecord r = e.getValue();
                    JSONObject o = new JSONObject();
                    o.put("verified", r.verified);
                    o.put("url", r.url != null ? r.url : "");
                    o.put("title", r.title != null ? r.title : "");
                    o.put("snippet", r.snippet != null ? r.snippet : "");
                    o.put("hasChineseSub", r.hasChineseSub);
                    o.put("checkedAtMs", r.checkedAtMs);
                    root.put(e.getKey(), o);
                }
                File f = new File(ctx.getFilesDir(), CACHE_FILE);
                try (FileOutputStream fos = new FileOutputStream(f)) {
                    fos.write(root.toString().getBytes(StandardCharsets.UTF_8));
                }
            } catch (Exception ignored) {
            }
        }
    }

    private static boolean isCacheFresh(IndexRecord rec, long now) {
        if (rec == null || rec.checkedAtMs <= 0L) return false;
        long age = now - rec.checkedAtMs;
        if (age < 0) return false;
        if (rec.verified) {
            long ttl = rec.hasChineseSub ? TTL_VERIFIED_SUB_MS : TTL_VERIFIED_BASE_MS;
            return age < ttl && rec.url != null && !rec.url.isEmpty();
        }
        return age < TTL_UNVERIFIED_MS;
    }

    public static void verifyBatch(
            Context ctx,
            List<Models.VideoItem> items,
            ProgressCallback progressCb
    ) {
        if (items == null || items.isEmpty()) return;
        ensureCacheLoaded(ctx);

        final int total = items.size();
        final AtomicInteger done = new AtomicInteger(0);
        final AtomicBoolean cacheDirty = new AtomicBoolean(false);
        final long now = System.currentTimeMillis();

        List<Models.VideoItem> toQuery = new ArrayList<>();
        for (Models.VideoItem item : items) {
            if (item == null || item.code == null || item.code.trim().isEmpty()) {
                int d = done.incrementAndGet();
                if (progressCb != null) progressCb.onProgress(d, total, "");
                continue;
            }
            String key = item.code.trim().toUpperCase(Locale.US);
            IndexRecord cached = CACHE.get(key);
            if (isCacheFresh(cached, now)) {
                applyRecord(item, cached);
                int d = done.incrementAndGet();
                if (progressCb != null) progressCb.onProgress(d, total, key);
            } else {
                toQuery.add(item);
            }
        }

        if (!toQuery.isEmpty()) {
            final CountDownLatch latch = new CountDownLatch(toQuery.size());
            ExecutorService pool = Executors.newFixedThreadPool(4);
            for (final Models.VideoItem item : toQuery) {
                pool.execute(() -> {
                    String code = item.code.trim().toUpperCase(Locale.US);
                    try {
                        IndexRecord rec = querySingleCode(code);
                        if (rec != null) {
                            CACHE.put(code, rec);
                            cacheDirty.set(true);
                            applyRecord(item, rec);
                        }
                    } finally {
                        int d = done.incrementAndGet();
                        if (progressCb != null) progressCb.onProgress(d, total, code);
                        latch.countDown();
                    }
                });
            }
            try {
                latch.await(120, TimeUnit.SECONDS);
            } catch (InterruptedException ignored) {
            } finally {
                pool.shutdownNow();
            }
        }

        if (cacheDirty.get()) {
            persistCache(ctx);
        }
    }

    private static void applyRecord(Models.VideoItem item, IndexRecord rec) {
        if (item == null || rec == null) return;
        item.jableVerified = rec.verified;
        if (rec.verified && rec.url != null && !rec.url.isEmpty()) {
            item.jableUrl = rec.url;
            item.jableHasChineseSub = rec.hasChineseSub;
            if (rec.title != null && !rec.title.isEmpty()) {
                item.jableTitle = rec.title;
            }
            if (rec.snippet != null && !rec.snippet.isEmpty()) {
                item.jableSnippet = rec.snippet;
                if (item.summary == null || item.summary.trim().isEmpty()) {
                    item.summary = rec.snippet;
                }
            }
        }
    }

    /**
     * Queries public search indexes for a single code.
     * Returns null if network failed across all engines (so we do not cache transient errors).
     */
    private static IndexRecord querySingleCode(String codeUpper) {
        String codeLower = codeUpper.toLowerCase(Locale.US);
        boolean anySearchSucceeded = false;

        // 1. Primary: Yahoo Japan (Google index) with inurl:<code> for exact + -c/-c1/-u suffix matching
        try {
            String q1 = "site:jable.tv/videos/ inurl:" + codeLower;
            String html = httpGet("https://search.yahoo.co.jp/search?p=" + urlEncode(q1), "");
            anySearchSucceeded = true;
            IndexRecord hit = parseSearchHtml(html, codeUpper, RX_YAHOO_CARD, true);
            if (hit != null) return hit;

            // 1b. Secondary query on Yahoo Japan with plain code (catches freshly indexed pages)
            Thread.sleep(80);
            String q2 = "site:jable.tv/videos/ " + codeUpper;
            String html2 = httpGet("https://search.yahoo.co.jp/search?p=" + urlEncode(q2), "");
            IndexRecord hit2 = parseSearchHtml(html2, codeUpper, RX_YAHOO_CARD, true);
            if (hit2 != null) return hit2;
        } catch (Exception ignored) {
        }

        // 2. Fallback: Bing Global (only if Yahoo JP failed or returned no hit)
        if (!anySearchSucceeded) {
            try {
                String q = "site:jable.tv/videos/ " + codeUpper;
                String html = httpGet(
                        "https://www.bing.com/search?q=" + urlEncode(q) + "&cc=us&setlang=en-us&adlt=off",
                        "SRCHHPGUSR=ADLT=OFF;_EDGE_S=mkt=en-us"
                );
                anySearchSucceeded = true;
                IndexRecord hit = parseSearchHtml(html, codeUpper, RX_BING_CARD, false);
                if (hit != null) return hit;
            } catch (Exception ignored) {
            }
        }

        // 3. Fallback: DuckDuckGo HTML (only if both above failed)
        if (!anySearchSucceeded) {
            try {
                String q = "site:jable.tv/videos/ " + codeUpper;
                String html = httpGet("https://html.duckduckgo.com/html/?q=" + urlEncode(q) + "&kp=-2", "");
                anySearchSucceeded = true;
                IndexRecord hit = parseSearchHtml(html, codeUpper, RX_DDG_CARD, false);
                if (hit != null) return hit;
            } catch (Exception ignored) {
            }
        }

        if (!anySearchSucceeded) {
            return null;
        }

        IndexRecord miss = new IndexRecord();
        miss.verified = false;
        miss.checkedAtMs = System.currentTimeMillis();
        return miss;
    }

    private static class Candidate {
        int priority; // lower is better: 1 = -c/-ch subbed, 2 = exact code, 3 = other valid suffix
        String url;
        String title;
        String snippet;
        boolean hasChineseSub;
    }

    private static IndexRecord parseSearchHtml(
            String html,
            String codeUpper,
            Pattern cardPattern,
            boolean isYahoo
    ) {
        if (html == null || html.isEmpty()) return null;
        String codeLower = codeUpper.toLowerCase(Locale.US);
        Candidate best = null;

        // Pass 1: structured result cards (yields URL + title + summary)
        Matcher cardM = cardPattern.matcher(html);
        while (cardM.find()) {
            String card = cardM.group();
            String matchedSlug = findBestMatchingSlug(card, codeLower);
            if (matchedSlug == null) continue;

            Candidate c = buildCandidate(matchedSlug, codeUpper, card, isYahoo);
            if (isBetter(c, best)) {
                best = c;
            }
        }

        // Pass 2: fallback scan across raw HTML in case markup changed slightly
        if (best == null) {
            String matchedSlug = findBestMatchingSlug(html, codeLower);
            if (matchedSlug != null) {
                best = buildCandidate(matchedSlug, codeUpper, "", isYahoo);
            }
        }

        if (best == null) return null;

        IndexRecord rec = new IndexRecord();
        rec.verified = true;
        rec.url = best.url;
        rec.title = best.title;
        rec.snippet = best.snippet;
        rec.hasChineseSub = best.hasChineseSub;
        rec.checkedAtMs = System.currentTimeMillis();
        return rec;
    }

    private static Candidate buildCandidate(String rawSlug, String codeUpper, String cardHtml, boolean isYahoo) {
        String codeLower = codeUpper.toLowerCase(Locale.US);
        String slugLower = rawSlug.toLowerCase(Locale.US);
        int prio = slugPriority(slugLower, codeLower);

        String rawTitle = "";
        String rawSnippet = "";
        if (cardHtml != null && !cardHtml.isEmpty()) {
            Matcher h3M = RX_H3.matcher(cardHtml);
            if (h3M.find()) {
                rawTitle = cleanHtmlText(h3M.group(1));
            } else {
                Matcher h2M = RX_H2.matcher(cardHtml);
                if (h2M.find()) rawTitle = cleanHtmlText(h2M.group(1));
            }

            if (isYahoo) {
                Matcher sM = RX_YAHOO_SUM.matcher(cardHtml);
                if (sM.find()) rawSnippet = cleanHtmlText(sM.group(1));
            }
            if (rawSnippet.isEmpty()) {
                Matcher pM = RX_P.matcher(cardHtml);
                if (pM.find()) rawSnippet = cleanHtmlText(pM.group(1));
            }
        }

        String cleanedTitle = cleanJableTitle(rawTitle, codeUpper);
        String cleanedSnippet = cleanJableSnippet(rawSnippet, codeUpper, cleanedTitle);

        boolean subFromSlug = prio == 1;
        boolean subFromText = containsChineseSubHint(rawTitle) || containsChineseSubHint(rawSnippet);

        Candidate c = new Candidate();
        c.priority = prio;
        c.url = "https://jable.tv/videos/" + rawSlug + "/";
        c.title = cleanedTitle;
        c.snippet = cleanedSnippet;
        c.hasChineseSub = subFromSlug || subFromText;
        return c;
    }

    private static boolean isBetter(Candidate a, Candidate b) {
        if (b == null) return true;
        if (a.priority != b.priority) return a.priority < b.priority;
        if (a.hasChineseSub != b.hasChineseSub) return a.hasChineseSub;
        int scoreA = (a.title.isEmpty() ? 0 : 2) + (a.snippet.isEmpty() ? 0 : 1);
        int scoreB = (b.title.isEmpty() ? 0 : 2) + (b.snippet.isEmpty() ? 0 : 1);
        return scoreA > scoreB;
    }

    private static String findBestMatchingSlug(String text, String codeLower) {
        if (text == null || text.isEmpty()) return null;
        String bestSlug = null;
        int bestPrio = Integer.MAX_VALUE;

        Matcher m = RX_JABLE_URL.matcher(text);
        while (m.find()) {
            String slug = m.group(1);
            int p = slugPriority(slug.toLowerCase(Locale.US), codeLower);
            if (p < bestPrio) {
                bestPrio = p;
                bestSlug = slug;
            }
        }

        Matcher em = RX_JABLE_ENCODED_URL.matcher(text);
        while (em.find()) {
            String slug = em.group(1);
            try {
                slug = URLDecoder.decode(slug, StandardCharsets.UTF_8.name());
            } catch (Exception ignored) {
            }
            int p = slugPriority(slug.toLowerCase(Locale.US), codeLower);
            if (p < bestPrio) {
                bestPrio = p;
                bestSlug = slug;
            }
        }

        return bestPrio < Integer.MAX_VALUE ? bestSlug : null;
    }

    /**
     * Strict slug verification:
     *   1 -> Chinese-subbed variant (e.g. code-c, code-c1, code-ch, code-cn, code-uc)
     *   2 -> Exact video code (e.g. code)
     *   3 -> Other known Jable suffix (e.g. code-u, code-1, code-2, code-hd, code-r, code-v2)
     *   Integer.MAX_VALUE -> Not a match
     */
    static int slugPriority(String slugLower, String codeLower) {
        if (slugLower == null || codeLower == null || slugLower.isEmpty() || codeLower.isEmpty()) {
            return Integer.MAX_VALUE;
        }
        if (slugLower.equals(codeLower)) {
            return 2;
        }
        String prefix = codeLower + "-";
        if (!slugLower.startsWith(prefix)) {
            return Integer.MAX_VALUE;
        }
        String suffix = slugLower.substring(prefix.length());
        if (suffix.isEmpty()) return Integer.MAX_VALUE;

        if (suffix.matches("^(?:c\\d*|ch|cn|uc)(?:-\\d+)?$")) {
            return 1;
        }
        if (suffix.matches("^(?:u|r|hd|4k|v\\d+|\\d{1,2}|[a-z]{1,2}\\d?)$")) {
            return 3;
        }
        return Integer.MAX_VALUE;
    }

    private static boolean containsChineseSubHint(String text) {
        if (text == null || text.isEmpty()) return false;
        return text.contains("中文字幕") || text.contains("中国語字幕") || text.contains("中國語字幕");
    }

    private static String cleanJableTitle(String rawTitle, String codeUpper) {
        if (rawTitle == null) return "";
        String t = rawTitle.trim();
        t = t.replaceAll("\\s*[-|–—]\\s*Jable\\.TV.*$", "").trim();
        t = t.replaceAll("(?i)^" + Pattern.quote(codeUpper) + "(?:-[a-z0-9]+)?\\s*[:：\\-]?\\s*", "").trim();
        // Drop heavily truncated fragments ending with "..." if too short
        if (t.endsWith("...") || t.endsWith("…")) {
            // Keep if still reasonably descriptive; TextLocalizer will compare against DMM full title
            return t;
        }
        return t;
    }

    private static String cleanJableSnippet(String rawSnippet, String codeUpper, String cleanedTitle) {
        if (rawSnippet == null || rawSnippet.isEmpty()) return "";
        String s = rawSnippet.trim();
        // Remove leading relative date from Yahoo JP snippet (e.g., "4日前 - ")
        s = s.replaceAll("^\\d+\\s*[日天週周個月月年]+前\\s*[-·•]?\\s*", "").trim();
        // Remove spam / footer / UI chrome fragments commonly indexed from Jable pages
        s = s.replaceAll("//[^\\s]+裸聊[^\\n]*", "");
        s = s.replaceAll("Copyright\\s*©?\\s*\\d{4}\\s*Jable\\.TV.*$", "");
        s = s.replaceAll("Premium\\s*Sex⭐?\\s*\\d*", "");
        s = s.replaceAll("問題(?:回報|フィードバック).*$", "");
        s = s.replaceAll("広告宣伝.*$", "");
        s = s.replaceAll("\\b\\d{1,2}:\\d{2}:\\d{2}\\b", "");
        // Remove view-count number clusters like "4 天前 839 082" or "1 年前 1 078 001"
        s = s.replaceAll("\\b\\d+\\s*(?:天|日|週|周|個?月|ヶ月|年)前\\s*(?:\\d{1,3}(?:\\s+\\d{3})*)?", "");
        // Strip leading duplicate code
        s = s.replaceAll("(?i)^" + Pattern.quote(codeUpper) + "(?:-[a-z0-9]+)?\\s*[:：\\-]?\\s*", "").trim();

        // If snippet starts with the exact same text as the title, strip that redundant prefix
        if (cleanedTitle != null && !cleanedTitle.isEmpty()) {
            String titlePrefix = cleanedTitle.replaceAll("[.…]+$", "").trim();
            if (titlePrefix.length() >= 8 && s.startsWith(titlePrefix)) {
                s = s.substring(titlePrefix.length()).replaceAll("^[.…\\s·•。,-]+", "").trim();
            }
        }

        s = s.replaceAll("\\s{2,}", " ").replaceAll("^[.·•\\s,-]+", "").trim();
        // Drop if only tiny residual junk (numbers/initials)
        String meaningful = s.replaceAll("[\\d\\s\\p{Punct}○●⭐]+", "");
        if (meaningful.length() < 4) return "";
        return s;
    }

    private static String cleanHtmlText(String s) {
        if (s == null || s.isEmpty()) return "";
        String noTags = RX_HTML_TAG.matcher(s).replaceAll(" ");
        String decoded = Html.fromHtml(noTags, Html.FROM_HTML_MODE_LEGACY).toString();
        return decoded.replaceAll("\\s+", " ").trim();
    }

    private static String httpGet(String url, String cookie) throws Exception {
        Request.Builder rb = new Request.Builder()
                .url(url)
                .header("User-Agent", UA)
                .header("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8")
                .header("Accept-Language", "zh-TW,zh;q=0.9,ja-JP;q=0.8,en;q=0.6");
        if (cookie != null && !cookie.isEmpty()) {
            rb.header("Cookie", cookie);
        }
        try (Response resp = HTTP.newCall(rb.build()).execute()) {
            if (!resp.isSuccessful() || resp.body() == null) {
                throw new Exception("HTTP " + resp.code());
            }
            return resp.body().string();
        }
    }

    private static String urlEncode(String s) {
        try {
            return URLEncoder.encode(s, StandardCharsets.UTF_8.name());
        } catch (Exception e) {
            return s;
        }
    }

    private static String readFileText(File f) throws Exception {
        ByteArrayOutputStream baos = new ByteArrayOutputStream();
        try (FileInputStream fis = new FileInputStream(f)) {
            byte[] buf = new byte[4096];
            int n;
            while ((n = fis.read(buf)) != -1) baos.write(buf, 0, n);
        }
        return new String(baos.toByteArray(), StandardCharsets.UTF_8);
    }
}
