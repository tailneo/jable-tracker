package com.aiforone.jabletracker;

import android.content.Context;
import android.text.Html;
import android.util.Base64;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.net.URLDecoder;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Date;
import java.util.HashMap;
import java.util.Iterator;
import java.util.LinkedHashMap;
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

import okhttp3.FormBody;
import okhttp3.MediaType;
import okhttp3.OkHttpClient;
import okhttp3.Request;
import okhttp3.RequestBody;
import okhttp3.Response;

/**
 * Verifies whether video codes are indexed on jable.tv via:
 *  - Optional Serper.dev (Google) or Brave Search API (with automatic fallback to free engines)
 *  - Free multi-engine cascade: Yahoo Japan -> Bing Global (HTML + RSS, u=a1 Base64 decode, cn.bing.com detection)
 *    -> DuckDuckGo Lite POST (HTTP 202 & challenge detection) + DDG HTML fallback
 *  - 4-code batch OR queries with per-item fallback and strict per-item itemOk tracking so transient
 *    network errors / bot challenges / cn.bing.com hijacks are NEVER cached as verified=false.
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
        public String jablePublishedText = "";
        public long jablePublishedMs = 0L;
        public boolean listingDateChecked = false;
        public int listingDateVer = 0;
        public long checkedAtMs;
    }

    public static class CacheStats {
        public int totalCount;
        public int verifiedCount;
        public int unverifiedCount;
        public int chineseSubCount;
        public long sizeBytes;
    }

    private static class SearchHit {
        String slug;
        String url;
        String rawLink = "";
        String title = "";
        String snippet = "";
        String apiDate = "";
    }

    private static class EngineQueryResult {
        boolean cleanSuccess;
        boolean blockedOrChallenged;
        boolean bingCnHijacked;
        int statusCode;
        String error = "";
        List<SearchHit> hits = new ArrayList<>();
    }

    private static class DiagnosticSession {
        final long startMs = System.currentTimeMillis();
        final AtomicInteger totalRequested = new AtomicInteger();
        final AtomicInteger skippedSeen = new AtomicInteger();
        final AtomicInteger cacheHits = new AtomicInteger();
        final AtomicInteger batchQueries = new AtomicInteger();
        final AtomicInteger batchHits = new AtomicInteger();
        final AtomicInteger fallbackQueries = new AtomicInteger();
        final AtomicInteger liveVerified = new AtomicInteger();
        final AtomicInteger liveUnverified = new AtomicInteger();
        final AtomicInteger liveIndeterminate = new AtomicInteger();
        final AtomicInteger serperOk = new AtomicInteger();
        final AtomicInteger serperErr = new AtomicInteger();
        final AtomicInteger braveOk = new AtomicInteger();
        final AtomicInteger braveErr = new AtomicInteger();
        final AtomicInteger yahooOk = new AtomicInteger();
        final AtomicInteger yahooBlocked = new AtomicInteger();
        final AtomicInteger bingOk = new AtomicInteger();
        final AtomicInteger bingCnRedirect = new AtomicInteger();
        final AtomicInteger bingBlocked = new AtomicInteger();
        final AtomicInteger ddgOk = new AtomicInteger();
        final AtomicInteger ddgBlocked = new AtomicInteger();
        volatile String configuredProvider = "auto";
        volatile String lastApiError = "";

        String buildReport() {
            long elapsedMs = Math.max(1L, System.currentTimeMillis() - startMs);
            String ts = new SimpleDateFormat("HH:mm:ss", Locale.CHINA).format(new Date(startMs));
            StringBuilder sb = new StringBuilder();
            sb.append("核验时间：").append(ts)
                    .append(String.format(Locale.US, "（耗时 %.1fs）\n", elapsedMs / 1000.0));
            sb.append("当前引擎模式：").append(providerLabel(configuredProvider)).append("\n");
            sb.append("任务统计：总计 ").append(totalRequested.get())
                    .append(" · 缓存命中 ").append(cacheHits.get())
                    .append(" · 已看跳过 ").append(skippedSeen.get()).append("\n");
            sb.append("实时核验：已收录 ").append(liveVerified.get())
                    .append(" · 未收录 ").append(liveUnverified.get())
                    .append(" · 网络/拦截未缓存 ").append(liveIndeterminate.get()).append("\n");
            sb.append("批量优化：4合1 OR 查询 ").append(batchQueries.get())
                    .append(" 次（直接命中 ").append(batchHits.get())
                    .append(" 部），单片补查 ").append(fallbackQueries.get()).append(" 次\n");
            sb.append("引擎明细：\n");
            if (serperOk.get() > 0 || serperErr.get() > 0) {
                sb.append("  · Serper API：成功 ").append(serperOk.get())
                        .append(" / 失败 ").append(serperErr.get()).append("\n");
            }
            if (braveOk.get() > 0 || braveErr.get() > 0) {
                sb.append("  · Brave API：成功 ").append(braveOk.get())
                        .append(" / 失败 ").append(braveErr.get()).append("\n");
            }
            sb.append("  · Yahoo Japan：有效 ").append(yahooOk.get())
                    .append(" / 拦截或失败 ").append(yahooBlocked.get()).append("\n");
            sb.append("  · Bing Global：有效 ").append(bingOk.get())
                    .append(" / cn.bing劫持 ").append(bingCnRedirect.get())
                    .append(" / 拦截或失败 ").append(bingBlocked.get()).append("\n");
            sb.append("  · DuckDuckGo Lite：有效 ").append(ddgOk.get())
                    .append(" / 202限流或失败 ").append(ddgBlocked.get());
            if (lastApiError != null && !lastApiError.isEmpty()) {
                sb.append("\n\n最近 API 错误：").append(lastApiError);
            }
            if (bingCnRedirect.get() > 0) {
                sb.append("\n\n提示：检测到 Bing 被重定向至国内版 cn.bing.com，已自动屏蔽该误判结果；建议开启海外代理或配置免费 Serper/Brave API Key。");
            } else if (liveIndeterminate.get() > 0) {
                sb.append("\n\n提示：部分番号因搜索引擎触发反爬/限流未能确认，已跳过写入“未收录”缓存，稍后刷新可重试。");
            }
            return sb.toString();
        }
    }

    private static final String CACHE_FILE = "jable_index_cache.json";
    private static final long TTL_VERIFIED_SUB_MS = 7L * 24 * 60 * 60 * 1000L;     // 7 days
    private static final long TTL_VERIFIED_BASE_MS = 3L * 24 * 60 * 60 * 1000L;    // 3 days
    private static final long TTL_UNVERIFIED_MS = 3L * 60 * 60 * 1000L;            // 3 hours
    private static final int MAX_CACHE_ENTRIES = 1500;
    private static final int OR_BATCH_SIZE = 4;

    private static final MediaType JSON_TYPE = MediaType.get("application/json; charset=utf-8");

    private static final OkHttpClient HTTP = new OkHttpClient.Builder()
            .dns(IPv4FirstDns.INSTANCE)
            .connectTimeout(10, TimeUnit.SECONDS)
            .readTimeout(12, TimeUnit.SECONDS)
            .followRedirects(true)
            .followSslRedirects(true)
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
    private static final Pattern RX_RSS_ITEM = Pattern.compile(
            "<item\\b[^>]*>([\\s\\S]*?)</item>",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_RSS_LINK = Pattern.compile("<link>([\\s\\S]*?)</link>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_RSS_TITLE = Pattern.compile("<title>([\\s\\S]*?)</title>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_RSS_DESC = Pattern.compile("<description>([\\s\\S]*?)</description>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_DDG_CARD = Pattern.compile(
            "<div\\s+class=\"result[\\s\"][\\s\\S]*?(?=<div\\s+class=\"result[\\s\"]|$)",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_ANCHOR = Pattern.compile(
            "<a\\b([^>]*)>([\\s\\S]*?)</a>",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_HREF = Pattern.compile(
            "href\\s*=\\s*\"([^\"]+)\"",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_DDG_LITE_SNIPPET = Pattern.compile(
            "<td\\b[^>]*class=\"[^\"]*result-snippet[^\"]*\"[^>]*>([\\s\\S]*?)</td>",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_BING_H2_LINK = Pattern.compile(
            "<h2[^>]*>\\s*<a[^>]+href=\"([^\"]+)\"[^>]*>([\\s\\S]*?)</a>",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_BING_CITE = Pattern.compile("<cite\\b[^>]*>([\\s\\S]*?)</cite>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_BING_U_PARAM = Pattern.compile("[?&]u=(a1[A-Za-z0-9\\-_]+)");
    private static final Pattern RX_DDG_UDDG = Pattern.compile("[?&]uddg=([^&\"']+)", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_JABLE_URL = Pattern.compile(
            "https?://(?:(?:www|en|jp)\\.)?jable\\.tv/(?:s\\d+/)?videos/([A-Za-z0-9_-]+)/?",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_REL_ZH_JA = Pattern.compile(
            "(?<!\\d)(\\d{1,3})\\s*(分鐘|分钟|分|小時|小时|時間|时间|星期|禮拜|礼拜|週間|周間|週|周|個月|个月|ヶ月|か月|天|日|年)\\s*前"
    );
    private static final Pattern RX_REL_ZH_JA_WITH_VIEWS = Pattern.compile(
            "(?<!\\d)(\\d{1,3})\\s*(分鐘|分钟|分|小時|小时|時間|时间|星期|禮拜|礼拜|週間|周間|週|周|個月|个月|ヶ月|か月|天|日|年)\\s*前[\\s·•|]+(?:\\d{1,3}(?:[\\s,]\\d{3})+|\\d{3,})"
    );
    private static final Pattern RX_REL_EN = Pattern.compile(
            "\\b(\\d{1,3}|a|an)\\s+(minutes?|mins?|hours?|hrs?|days?|weeks?|months?|years?)\\s+ago\\b",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_REL_EN_WITH_VIEWS = Pattern.compile(
            "\\b(\\d{1,3}|a|an)\\s+(minutes?|mins?|hours?|hrs?|days?|weeks?|months?|years?)\\s+ago\\b[\\s·•|]+(?:\\d{1,3}(?:[\\s,]\\d{3})+|\\d{3,})",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_LABELED_ISO_DATE = Pattern.compile(
            "(?:上市[於于]|発売(?:された)?|released?(?:\\s+on)?|上傳[於于]|上传[于於])\\s*(\\d{4})[-/年](\\d{1,2})[-/月](\\d{1,2})日?",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_EXPLICIT_ISO_DATE = Pattern.compile(
            "(?:上市[於于]|発売(?:された)?|released?(?:\\s+on)?|上傳[於于]|上传[于於])?\\s*(\\d{4})[-/年](\\d{1,2})[-/月](\\d{1,2})日?",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_JABLE_COMMENT_CUT = Pattern.compile(
            "(?:Premium\\s+Sex|問題回報|問題フィードバック|Report\\s+Video|登入後即可留言|ログインした後コメント|Thank\\s+you!\\s+Your\\s+comment|留言\\s*\\(|コメント\\s*\\(|載入更多|もっと見る)",
            Pattern.CASE_INSENSITIVE
    );

    private static class PublishInfo {
        String displayText = "";
        int ageDays = -1;
        long estimatedPublishMs = 0L;
        int confidence = 0; // 3 = header/labeled date, 2 = pre-comment snippet / calendar apiDate, 1 = relative apiDate
    }

    private static String stripJableCommentTail(String snippet) {
        if (snippet == null) return "";
        String s = snippet.trim();
        if (s.isEmpty()) return "";
        Matcher m = RX_JABLE_COMMENT_CUT.matcher(s);
        return m.find() ? s.substring(0, m.start()).trim() : s;
    }

    private static PublishInfo buildRelPublishInfo(int relDays, String rawRelLabel, long refMs, int cacheDeltaDays, int confidence) {
        PublishInfo info = new PublishInfo();
        info.estimatedPublishMs = refMs - relDays * 24L * 60 * 60 * 1000L;
        info.ageDays = relDays + cacheDeltaDays;
        info.displayText = cacheDeltaDays >= 2 ? formatAgeDaysLabel(info.ageDays) : rawRelLabel;
        info.confidence = confidence;
        return info;
    }

    private static PublishInfo parseRelZhJa(Matcher mZh, long refMs, int cacheDeltaDays, int confidence) {
        if (!mZh.find()) return null;
        try {
            int n = Integer.parseInt(mZh.group(1));
            String unit = mZh.group(2);
            if ("分鐘".equals(unit) || "分钟".equals(unit) || "分".equals(unit)) {
                return buildRelPublishInfo(0, "刚刚", refMs, cacheDeltaDays, confidence);
            } else if ("小時".equals(unit) || "小时".equals(unit) || "時間".equals(unit) || "时间".equals(unit)) {
                return buildRelPublishInfo(0, n + "小时前", refMs, cacheDeltaDays, confidence);
            } else if ("天".equals(unit) || "日".equals(unit)) {
                return buildRelPublishInfo(n, n + "天前", refMs, cacheDeltaDays, confidence);
            } else if ("星期".equals(unit) || "禮拜".equals(unit) || "礼拜".equals(unit)
                    || "週間".equals(unit) || "周間".equals(unit) || "週".equals(unit) || "周".equals(unit)) {
                return buildRelPublishInfo(n * 7, n + "周前", refMs, cacheDeltaDays, confidence);
            } else if ("個月".equals(unit) || "个月".equals(unit) || "ヶ月".equals(unit) || "か月".equals(unit)) {
                return buildRelPublishInfo(n * 30, n + "个月前", refMs, cacheDeltaDays, confidence);
            } else if ("年".equals(unit)) {
                return buildRelPublishInfo(n * 365, n + "年前", refMs, cacheDeltaDays, confidence);
            }
        } catch (NumberFormatException ignored) {
        }
        return null;
    }

    private static PublishInfo parseRelEn(Matcher mEn, long refMs, int cacheDeltaDays, int confidence) {
        if (!mEn.find()) return null;
        String tok = mEn.group(1).toLowerCase(Locale.US);
        int n = ("a".equals(tok) || "an".equals(tok)) ? 1 : 0;
        if (n == 0) {
            try { n = Integer.parseInt(tok); } catch (NumberFormatException ignored) {}
        }
        String unit = mEn.group(2).toLowerCase(Locale.US);
        if (unit.startsWith("min")) return buildRelPublishInfo(0, "刚刚", refMs, cacheDeltaDays, confidence);
        if (unit.startsWith("hour") || unit.startsWith("hr")) return buildRelPublishInfo(0, n + "小时前", refMs, cacheDeltaDays, confidence);
        if (unit.startsWith("day")) return buildRelPublishInfo(n, n + "天前", refMs, cacheDeltaDays, confidence);
        if (unit.startsWith("week")) return buildRelPublishInfo(n * 7, n + "周前", refMs, cacheDeltaDays, confidence);
        if (unit.startsWith("month")) return buildRelPublishInfo(n * 30, n + "个月前", refMs, cacheDeltaDays, confidence);
        if (unit.startsWith("year")) return buildRelPublishInfo(n * 365, n + "年前", refMs, cacheDeltaDays, confidence);
        return null;
    }

    private static PublishInfo buildDatePublishInfo(Date dt, long now, int confidence) {
        PublishInfo info = new PublishInfo();
        info.estimatedPublishMs = dt.getTime();
        info.ageDays = (int) Math.max(0L, (now - dt.getTime()) / (24L * 60 * 60 * 1000L));
        info.displayText = new SimpleDateFormat("yyyy/MM/dd", Locale.US).format(dt);
        info.confidence = confidence;
        return info;
    }

    public static boolean isExactCalendarDate(String s) {
        return s != null && s.trim().matches("^\\d{4}/\\d{2}/\\d{2}$");
    }

    // Confidence: 4 = explicit Jable 上市於 / 発売された / Released on YYYY-MM-DD in snippet (highest!);
    //             3 = explicit calendar apiDate (e.g. "2026年12月17日", "Dec 17, 2026");
    //             2 = Jable header relAge+views or pre-comment snippet relAge (fallback for CN-sub updated pages);
    //             1 = relative apiDate fallback
    private static PublishInfo extractJablePublishInfo(String snippet, String apiDate, long checkedAtMs) {
        long now = System.currentTimeMillis();
        long refMs = checkedAtMs > 1577836800000L ? checkedAtMs : now;
        int cacheDeltaDays = (int) Math.max(0L, (now - refMs) / (24L * 60 * 60 * 1000L));

        // Level 1 (conf=4): Explicit Jable 上市於 / 発売された / Released on YYYY-MM-DD in snippet
        if (snippet != null && !snippet.isEmpty()) {
            Matcher lm = RX_LABELED_ISO_DATE.matcher(snippet);
            if (lm.find()) {
                Date dt = tryBuildYmd(lm.group(1), lm.group(2), lm.group(3));
                if (dt != null) return buildDatePublishInfo(dt, now, 4);
            }
        }

        // Level 2 (conf=3): Explicit calendar apiDate (NOT relative "5 天前" comment recrawls)
        if (apiDate != null && !apiDate.trim().isEmpty()) {
            Date apiDt = tryParseExplicitDate(apiDate);
            if (apiDt != null) return buildDatePublishInfo(apiDt, now, 3);
        }

        String preComment = stripJableCommentTail(snippet);

        // Level 3 (conf=2): Fallback to Jable video header relative time (for CN-sub updated pages without 上市於)
        if (!preComment.isEmpty()) {
            PublishInfo p = parseRelZhJa(RX_REL_ZH_JA_WITH_VIEWS.matcher(preComment), refMs, cacheDeltaDays, 2);
            if (p != null) return p;
            p = parseRelEn(RX_REL_EN_WITH_VIEWS.matcher(preComment), refMs, cacheDeltaDays, 2);
            if (p != null) return p;
            p = parseRelZhJa(RX_REL_ZH_JA.matcher(preComment), refMs, cacheDeltaDays, 2);
            if (p != null) return p;
            p = parseRelEn(RX_REL_EN.matcher(preComment), refMs, cacheDeltaDays, 2);
            if (p != null) return p;
            if (preComment.toLowerCase(Locale.US).contains("yesterday") || preComment.contains("昨天")) {
                return buildRelPublishInfo(1, "1天前", refMs, cacheDeltaDays, 2);
            }
            Date preDt = tryParseExplicitDate(preComment);
            if (preDt != null) return buildDatePublishInfo(preDt, now, 2);
        }

        // Level 4 (conf=1): Relative apiDate lowest fallback
        if (apiDate != null && !apiDate.trim().isEmpty()) {
            PublishInfo p = parseRelZhJa(RX_REL_ZH_JA.matcher(apiDate), refMs, cacheDeltaDays, 1);
            if (p != null) return p;
            p = parseRelEn(RX_REL_EN.matcher(apiDate), refMs, cacheDeltaDays, 1);
            if (p != null) return p;
            if (apiDate.toLowerCase(Locale.US).contains("yesterday") || apiDate.contains("昨天")) {
                return buildRelPublishInfo(1, "1天前", refMs, cacheDeltaDays, 1);
            }
        }
        return null;
    }

    private static Date tryBuildYmd(String ys, String ms, String ds) {
        try {
            int y = Integer.parseInt(ys);
            int mo = Integer.parseInt(ms);
            int d = Integer.parseInt(ds);
            if (y >= 2015 && y <= 2035 && mo >= 1 && mo <= 12 && d >= 1 && d <= 31) {
                SimpleDateFormat sdf = new SimpleDateFormat("yyyy-M-d", Locale.US);
                sdf.setLenient(false);
                return sdf.parse(y + "-" + mo + "-" + d);
            }
        } catch (Exception ignored) {
        }
        return null;
    }

    private static Date tryParseExplicitDate(String text) {
        if (text == null || text.trim().isEmpty()) return null;
        Matcher m = RX_EXPLICIT_ISO_DATE.matcher(text);
        if (m.find()) {
            try {
                int y = Integer.parseInt(m.group(1));
                int mo = Integer.parseInt(m.group(2));
                int d = Integer.parseInt(m.group(3));
                if (y >= 2015 && y <= 2035 && mo >= 1 && mo <= 12 && d >= 1 && d <= 31) {
                    SimpleDateFormat sdf = new SimpleDateFormat("yyyy-M-d", Locale.US);
                    sdf.setLenient(false);
                    return sdf.parse(y + "-" + mo + "-" + d);
                }
            } catch (Exception ignored) {
            }
        }
        String[] fmts = {"MMM d, yyyy", "MMMM d, yyyy", "yyyy-MM-dd", "yyyy/MM/dd"};
        for (String fmt : fmts) {
            try {
                SimpleDateFormat sdf = new SimpleDateFormat(fmt, Locale.US);
                sdf.setLenient(false);
                Date dt = sdf.parse(text.trim());
                if (dt != null && dt.getTime() > 1420070400000L) return dt;
            } catch (Exception ignored) {
            }
        }
        return null;
    }

    public static String formatAgeDaysLabel(int days) {
        if (days <= 0) return "今天";
        if (days < 7) return days + "天前";
        if (days < 30) return (days / 7) + "周前";
        if (days < 365) return Math.max(1, days / 30) + "个月前";
        return Math.max(1, days / 365) + "年前";
    }

    public static int getEffectiveAgeDays(Models.VideoItem it) {
        if (it == null) return -1;
        if (it.jableAgeDays >= 0) return it.jableAgeDays;
        if (it.releaseDate != null && it.releaseDate.trim().matches("^\\d{4}/\\d{2}/\\d{2}$")) {
            try {
                SimpleDateFormat sdf = new SimpleDateFormat("yyyy/MM/dd", Locale.US);
                sdf.setLenient(false);
                Date dt = sdf.parse(it.releaseDate.trim());
                if (dt != null) {
                    return (int) ((System.currentTimeMillis() - dt.getTime()) / (24L * 60 * 60 * 1000L));
                }
            } catch (Exception ignored) {
            }
        }
        return -1;
    }

    public static boolean isWithinMaxAge(Models.VideoItem it, int maxAgeDays) {
        if (it == null || maxAgeDays <= 0) return true;
        int age = getEffectiveAgeDays(it);
        if (age < 0) return true;
        return age <= maxAgeDays;
    }

    public static long getJableRecencySortKey(Models.VideoItem it) {
        if (it == null) return 0L;
        if (it.jableAgeDays >= 0) {
            return 200_000_000L - Math.min(10_000_000L, it.jableAgeDays);
        }
        if (it.releaseDate != null && it.releaseDate.trim().matches("^\\d{4}/\\d{2}/\\d{2}$")) {
            try {
                String digits = it.releaseDate.trim().replace("/", "");
                return 100_000_000L + Long.parseLong(digits);
            } catch (Exception ignored) {
            }
        }
        return it.jableVerified ? 50_000_000L : 0L;
    }
    private static final Pattern RX_JABLE_ENCODED_URL = Pattern.compile(
            "jable\\.tv%2[fF](?:s\\d+%2[fF])?videos%2[fF]([A-Za-z0-9_%-]+)",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_JABLE_BARE_PATH = Pattern.compile(
            "jable\\.tv\\s*(?:/|›|&rsaquo;|>)\\s*(?:s\\d+\\s*(?:/|›|&rsaquo;|>)\\s*)?videos\\s*(?:/|›|&rsaquo;|>)\\s*([A-Za-z0-9_-]{3,48})",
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
    private static volatile String lastDiagnosticReport = "尚未执行 Jable 索引核验";

    public static String getLastDiagnosticReport() {
        return lastDiagnosticReport;
    }

    private static String providerLabel(String provider) {
        if ("serper".equalsIgnoreCase(provider)) return "Serper.dev Google API（失败自动降级免费引擎）";
        if ("brave".equalsIgnoreCase(provider)) return "Brave Search API（失败自动降级免费引擎）";
        return "免费多引擎自动切换（Yahoo JP → Bing → DDG Lite）";
    }

    private static void ensureCacheLoaded(Context ctx) {
        if (ctx == null || CACHE_LOADED.get()) return;
        synchronized (DISK_LOCK) {
            if (CACHE_LOADED.get()) return;
            try {
                File f = new File(ctx.getApplicationContext().getFilesDir(), CACHE_FILE);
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
                        rec.jablePublishedText = o.optString("jablePublishedText", "");
                        rec.jablePublishedMs = o.optLong("jablePublishedMs", 0L);
                        rec.listingDateChecked = o.optBoolean("listingDateChecked", false);
                        rec.listingDateVer = o.optInt("listingDateVer", 0);
                        rec.checkedAtMs = o.optLong("checkedAtMs", 0L);
                        CACHE.put(code.toUpperCase(Locale.US), rec);
                    }
                    trimMemoryCacheIfNeeded();
                }
            } catch (Exception ignored) {
            } finally {
                CACHE_LOADED.set(true);
            }
        }
    }

    private static void trimMemoryCacheIfNeeded() {
        if (CACHE.size() <= MAX_CACHE_ENTRIES) return;
        List<Map.Entry<String, IndexRecord>> entries = new ArrayList<>(CACHE.entrySet());
        entries.sort((a, b) -> Long.compare(a.getValue().checkedAtMs, b.getValue().checkedAtMs));
        int toDrop = entries.size() - MAX_CACHE_ENTRIES;
        for (int i = 0; i < toDrop; i++) {
            CACHE.remove(entries.get(i).getKey());
        }
    }

    private static void persistCache(Context ctx) {
        if (ctx == null) return;
        synchronized (DISK_LOCK) {
            try {
                trimMemoryCacheIfNeeded();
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
                    o.put("jablePublishedText", r.jablePublishedText != null ? r.jablePublishedText : "");
                    o.put("jablePublishedMs", r.jablePublishedMs);
                    o.put("listingDateChecked", r.listingDateChecked);
                    o.put("listingDateVer", r.listingDateVer);
                    o.put("checkedAtMs", r.checkedAtMs);
                    root.put(e.getKey(), o);
                }
                File f = new File(ctx.getApplicationContext().getFilesDir(), CACHE_FILE);
                WatchlistStore.writeTextAtomic(f, root.toString());
            } catch (Exception ignored) {
            }
        }
    }

    public static int clearUnverifiedCache(Context ctx) {
        ensureCacheLoaded(ctx);
        int removed = 0;
        for (Iterator<Map.Entry<String, IndexRecord>> it = CACHE.entrySet().iterator(); it.hasNext(); ) {
            Map.Entry<String, IndexRecord> e = it.next();
            if (e.getValue() == null || !e.getValue().verified) {
                it.remove();
                removed++;
            }
        }
        persistCache(ctx);
        return removed;
    }

    public static int clearAllCache(Context ctx) {
        ensureCacheLoaded(ctx);
        int removed = CACHE.size();
        CACHE.clear();
        if (ctx != null) {
            synchronized (DISK_LOCK) {
                File f = new File(ctx.getApplicationContext().getFilesDir(), CACHE_FILE);
                if (f.exists()) f.delete();
                File tmp = new File(ctx.getApplicationContext().getFilesDir(), CACHE_FILE + ".tmp");
                if (tmp.exists()) tmp.delete();
            }
        }
        return removed;
    }

    public static CacheStats getCacheStats(Context ctx) {
        ensureCacheLoaded(ctx);
        CacheStats st = new CacheStats();
        for (IndexRecord r : CACHE.values()) {
            if (r == null) continue;
            st.totalCount++;
            if (r.verified) {
                st.verifiedCount++;
                if (r.hasChineseSub) st.chineseSubCount++;
            } else {
                st.unverifiedCount++;
            }
        }
        if (ctx != null) {
            File f = new File(ctx.getApplicationContext().getFilesDir(), CACHE_FILE);
            if (f.exists()) st.sizeBytes = f.length();
        }
        return st;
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
        verifyBatch(ctx, items, null, false, progressCb);
    }

    public static void verifyBatch(
            Context ctx,
            List<Models.VideoItem> items,
            Models.PushConfig cfg,
            boolean skipSeen,
            ProgressCallback progressCb
    ) {
        if (items == null || items.isEmpty()) return;
        ensureCacheLoaded(ctx);

        final DiagnosticSession diag = new DiagnosticSession();
        diag.configuredProvider = (cfg != null && cfg.searchApiProvider != null) ? cfg.searchApiProvider : "auto";
        diag.totalRequested.set(items.size());

        final int total = items.size();
        final AtomicInteger done = new AtomicInteger(0);
        final AtomicBoolean cacheDirty = new AtomicBoolean(false);
        final long now = System.currentTimeMillis();

        // Group items by code so duplicates aren't queried twice
        Map<String, List<Models.VideoItem>> codeToItems = new LinkedHashMap<>();
        List<String> codesToQuery = new ArrayList<>();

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
                diag.cacheHits.incrementAndGet();
                int d = done.incrementAndGet();
                if (progressCb != null) progressCb.onProgress(d, total, key);
                continue;
            }
            if (skipSeen && !item.isNew) {
                if (cached != null) {
                    applyRecord(item, cached);
                }
                diag.skippedSeen.incrementAndGet();
                int d = done.incrementAndGet();
                if (progressCb != null) progressCb.onProgress(d, total, key);
                continue;
            }
            List<Models.VideoItem> bucket = codeToItems.get(key);
            if (bucket == null) {
                bucket = new ArrayList<>();
                codeToItems.put(key, bucket);
                codesToQuery.add(key);
            }
            bucket.add(item);
        }

        if (!codesToQuery.isEmpty()) {
            // Partition into 4-code OR batches
            List<List<String>> batches = new ArrayList<>();
            for (int i = 0; i < codesToQuery.size(); i += OR_BATCH_SIZE) {
                batches.add(new ArrayList<>(codesToQuery.subList(i, Math.min(codesToQuery.size(), i + OR_BATCH_SIZE))));
            }

            final CountDownLatch latch = new CountDownLatch(batches.size());
            ExecutorService pool = Executors.newFixedThreadPool(4);

            for (final List<String> batchCodes : batches) {
                pool.execute(() -> {
                    try {
                        Map<String, IndexRecord> batchMatched = new HashMap<>();
                        if (batchCodes.size() >= 2) {
                            diag.batchQueries.incrementAndGet();
                            batchMatched = queryOrBatch(batchCodes, cfg, diag);
                        }

                        for (String code : batchCodes) {
                            IndexRecord rec = batchMatched.get(code);
                            if (rec != null && rec.verified) {
                                diag.batchHits.incrementAndGet();
                                diag.liveVerified.incrementAndGet();
                                CACHE.put(code, rec);
                                cacheDirty.set(true);
                                applyToAll(codeToItems.get(code), rec);
                            } else {
                                // Per-item fallback: tracks per-item itemOk independently so failed/blocked
                                // fallback NEVER caches verified=false!
                                diag.fallbackQueries.incrementAndGet();
                                IndexRecord singleRec = querySingleCode(code, cfg, diag);
                                if (singleRec != null) {
                                    if (singleRec.verified) {
                                        diag.liveVerified.incrementAndGet();
                                    } else {
                                        diag.liveUnverified.incrementAndGet();
                                    }
                                    CACHE.put(code, singleRec);
                                    cacheDirty.set(true);
                                    applyToAll(codeToItems.get(code), singleRec);
                                } else {
                                    diag.liveIndeterminate.incrementAndGet();
                                }
                            }
                            List<Models.VideoItem> bucket = codeToItems.get(code);
                            int inc = bucket != null ? bucket.size() : 1;
                            int d = done.addAndGet(inc);
                            if (progressCb != null) progressCb.onProgress(Math.min(total, d), total, code);
                        }
                    } finally {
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

        // Stage 2: 4-code batch backfill for exact Jable 上市於 / 発売された YYYY/MM/DD dates (runs once per matched video!)
        if (backfillListingDates(items, cfg, diag)) {
            cacheDirty.set(true);
        }

        if (cacheDirty.get()) {
            persistCache(ctx);
        }
        lastDiagnosticReport = diag.buildReport();
    }

    private static final Pattern RX_AVWIKI_STREAM_DATE = Pattern.compile(
            "配信(?:開始)?日[：:\\s]*(?:</[^>]+>\\s*<[^>]+>\\s*)?(\\d{4})[-/年](\\d{1,2})[-/月](\\d{1,2})",
            Pattern.CASE_INSENSITIVE
    );

    private static PublishInfo fetchAvWikiListingDate(String codeUpper) {
        if (codeUpper == null || codeUpper.trim().isEmpty()) return null;
        try {
            String slug = URLEncoder.encode(codeUpper.trim().toLowerCase(Locale.US), StandardCharsets.UTF_8.name());
            Request req = new Request.Builder()
                    .url("https://av-wiki.net/" + slug + "/")
                    .header("User-Agent", UA)
                    .build();
            try (Response resp = HTTP.newCall(req).execute()) {
                if (!resp.isSuccessful() || resp.body() == null) return null;
                String html = resp.body().string();
                Matcher m = RX_AVWIKI_STREAM_DATE.matcher(html);
                if (m.find()) {
                    Date dt = tryBuildYmd(m.group(1), m.group(2), m.group(3));
                    if (dt != null) {
                        // Jable converts FANZA 配信開始日 (00:00 JST) to UTC (-1 calendar day) when showing 上市於
                        Date jableDt = new Date(dt.getTime() - 24L * 60 * 60 * 1000L);
                        return buildDatePublishInfo(jableDt, System.currentTimeMillis(), 3);
                    }
                }
            }
        } catch (Exception ignored) {
        }
        return null;
    }

    private static EngineQueryResult queryListingEngines(String query, Models.PushConfig cfg, DiagnosticSession diag) {
        EngineQueryResult qRes = null;
        if (hasConfiguredApi(cfg)) {
            qRes = queryConfiguredApi(query, cfg, diag);
        }
        if (qRes == null || !qRes.cleanSuccess) {
            qRes = queryYahooJapan(query, diag);
        }
        if (qRes == null || !qRes.cleanSuccess) {
            qRes = queryBingGlobal(query, diag);
        }
        return qRes;
    }

    private static boolean backfillListingDates(
            List<Models.VideoItem> items,
            Models.PushConfig cfg,
            DiagnosticSession diag
    ) {
        if (items == null || items.isEmpty()) return false;
        Map<String, List<Models.VideoItem>> needMap = new LinkedHashMap<>();
        List<String> needCodes = new ArrayList<>();
        for (Models.VideoItem it : items) {
            if (it == null || !it.jableVerified || it.code == null || it.code.trim().isEmpty()) continue;
            if (isExactCalendarDate(it.jablePublishedText)) continue;
            String key = it.code.trim().toUpperCase(Locale.US);
            IndexRecord rec = CACHE.get(key);
            if (rec != null && rec.listingDateVer >= 2) continue;
            List<Models.VideoItem> bucket = needMap.get(key);
            if (bucket == null) {
                bucket = new ArrayList<>();
                needMap.put(key, bucket);
                needCodes.add(key);
            }
            bucket.add(it);
        }
        if (needCodes.isEmpty()) return false;

        List<List<String>> batches = new ArrayList<>();
        for (int i = 0; i < needCodes.size(); i += OR_BATCH_SIZE) {
            batches.add(new ArrayList<>(needCodes.subList(i, Math.min(needCodes.size(), i + OR_BATCH_SIZE))));
        }

        final AtomicBoolean changed = new AtomicBoolean(false);
        final CountDownLatch latch = new CountDownLatch(batches.size());
        ExecutorService pool = Executors.newFixedThreadPool(3);
        for (final List<String> batchCodes : batches) {
            pool.execute(() -> {
                try {
                    StringBuilder qSb = new StringBuilder("site:jable.tv ");
                    if (batchCodes.size() == 1) {
                        qSb.append('"').append(batchCodes.get(0)).append('"');
                    } else {
                        qSb.append('(');
                        for (int i = 0; i < batchCodes.size(); i++) {
                            if (i > 0) qSb.append(" OR ");
                            qSb.append('"').append(batchCodes.get(i)).append('"');
                        }
                        qSb.append(')');
                    }
                    qSb.append(" (\"上市於\" OR \"発売された\")");
                    EngineQueryResult qRes = queryListingEngines(qSb.toString(), cfg, diag);
                    boolean batchOk = qRes != null && qRes.cleanSuccess;

                    long now = System.currentTimeMillis();
                    for (String code : batchCodes) {
                        PublishInfo exact = batchOk ? findExactListingDateInHits(qRes.hits, code, now) : null;

                        // Layer 2b: Single-code Jable 上市於 fallback when multi-code OR batch crowded out this code!
                        boolean itemOk = batchOk;
                        if (exact == null && batchCodes.size() > 1) {
                            String sq = "site:jable.tv \"" + code + "\" (\"上市於\" OR \"発売された\")";
                            EngineQueryResult sRes = queryListingEngines(sq, cfg, diag);
                            itemOk = sRes != null && sRes.cleanSuccess;
                            if (itemOk) exact = findExactListingDateInHits(sRes.hits, code, now);
                        }

                        // Layer 3: Zero-cost AV-Wiki 配信開始日 (-1d JST->UTC) fallback for truncated snippets / CN-sub pages
                        if (exact == null) {
                            exact = fetchAvWikiListingDate(code);
                        }

                        IndexRecord rec = CACHE.get(code);
                        if (exact != null) {
                            if (rec != null) {
                                rec.jablePublishedText = exact.displayText;
                                rec.jablePublishedMs = exact.estimatedPublishMs;
                                rec.listingDateChecked = true;
                                rec.listingDateVer = 2;
                            }
                            List<Models.VideoItem> bucket = needMap.get(code);
                            if (bucket != null) {
                                for (Models.VideoItem vi : bucket) {
                                    vi.jablePublishedText = exact.displayText;
                                    vi.jableAgeDays = exact.ageDays;
                                }
                            }
                            changed.set(true);
                        } else if (itemOk && rec != null) {
                            rec.listingDateChecked = true;
                            rec.listingDateVer = 2;
                            changed.set(true);
                        }
                    }
                } finally {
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
        return changed.get();
    }

    private static PublishInfo findExactListingDateInHits(List<SearchHit> hits, String codeUpper, long now) {
        if (hits == null || hits.isEmpty() || codeUpper == null) return null;
        String codeLower = codeUpper.toLowerCase(Locale.US);
        PublishInfo best = null;
        for (SearchHit h : hits) {
            if (h == null || h.slug == null) continue;
            if (slugPriority(h.slug.toLowerCase(Locale.US), codeLower) == Integer.MAX_VALUE) continue;
            PublishInfo pi = extractJablePublishInfo(h.snippet, h.apiDate, now);
            if (pi != null && pi.confidence >= 3 && isExactCalendarDate(pi.displayText)) {
                if (best == null || pi.confidence > best.confidence) {
                    best = pi;
                    if (best.confidence >= 4) return best;
                }
            }
        }
        return best;
    }

    /**
     * Re-verifies a single video live on demand without destroying cached translations on failure.
     * Returns true if at least one clean search engine answered (hit or confirmed miss).
     */
    public static boolean verifySingle(Context ctx, Models.VideoItem item, Models.PushConfig cfg) {
        if (item == null || item.code == null || item.code.trim().isEmpty()) return false;
        ensureCacheLoaded(ctx);
        String code = item.code.trim().toUpperCase(Locale.US);
        DiagnosticSession diag = new DiagnosticSession();
        diag.configuredProvider = (cfg != null && cfg.searchApiProvider != null) ? cfg.searchApiProvider : "auto";
        diag.totalRequested.set(1);
        diag.fallbackQueries.set(1);

        IndexRecord rec = querySingleCode(code, cfg, diag);
        if (rec == null) {
            diag.liveIndeterminate.set(1);
            lastDiagnosticReport = diag.buildReport();
            return false;
        }

        if (rec.verified) {
            diag.liveVerified.set(1);
            if (isExactCalendarDate(rec.jablePublishedText)) {
                rec.listingDateChecked = true;
            }
        } else {
            diag.liveUnverified.set(1);
        }
        CACHE.put(code, rec);
        applyRecord(item, rec);
        if (rec.verified && !isExactCalendarDate(item.jablePublishedText)) {
            List<Models.VideoItem> one = new ArrayList<>();
            one.add(item);
            backfillListingDates(one, cfg, diag);
        }
        persistCache(ctx);
        lastDiagnosticReport = diag.buildReport();
        return true;
    }

    private static void applyToAll(List<Models.VideoItem> items, IndexRecord rec) {
        if (items == null || rec == null) return;
        for (Models.VideoItem it : items) {
            applyRecord(it, rec);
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
            // Seamless upgrade: if cached snippet already contains exact 上市於 / 発売された YYYY-MM-DD, prefer it over relative label!
            boolean upgraded = false;
            if (!isExactCalendarDate(rec.jablePublishedText) && rec.snippet != null && !rec.snippet.isEmpty()) {
                Matcher lm = RX_LABELED_ISO_DATE.matcher(rec.snippet);
                if (lm.find()) {
                    Date ldt = tryBuildYmd(lm.group(1), lm.group(2), lm.group(3));
                    if (ldt != null) {
                        PublishInfo exact = buildDatePublishInfo(ldt, System.currentTimeMillis(), 4);
                        item.jablePublishedText = exact.displayText;
                        item.jableAgeDays = exact.ageDays;
                        rec.jablePublishedText = exact.displayText;
                        rec.jablePublishedMs = exact.estimatedPublishMs;
                        rec.listingDateChecked = true;
                        rec.listingDateVer = 2;
                        upgraded = true;
                    }
                }
            }
            if (!upgraded && rec.jablePublishedMs > 0L) {
                int effDays = (int) Math.max(0L, (System.currentTimeMillis() - rec.jablePublishedMs) / (24L * 60 * 60 * 1000L));
                int deltaSinceCheck = (int) Math.max(0L, (System.currentTimeMillis() - rec.checkedAtMs) / (24L * 60 * 60 * 1000L));
                item.jableAgeDays = effDays;
                if (rec.jablePublishedText != null && !rec.jablePublishedText.isEmpty()
                        && (deltaSinceCheck < 2 || rec.jablePublishedText.contains("/"))) {
                    item.jablePublishedText = rec.jablePublishedText;
                } else {
                    item.jablePublishedText = formatAgeDaysLabel(effDays);
                }
            } else if (!upgraded) {
                PublishInfo pi = extractJablePublishInfo(rec.snippet, rec.jablePublishedText, rec.checkedAtMs);
                if (pi != null) {
                    item.jablePublishedText = pi.displayText;
                    item.jableAgeDays = pi.ageDays;
                } else if (rec.jablePublishedText != null && !rec.jablePublishedText.isEmpty()) {
                    item.jablePublishedText = rec.jablePublishedText;
                }
            }
        }
    }

    /**
     * Executes a 4-code OR batch query: site:jable.tv ("CODE1" OR "CODE2" OR "CODE3" OR "CODE4")
     * and returns verified IndexRecords for any matched codes. Never returns verified=false.
     */
    private static Map<String, IndexRecord> queryOrBatch(
            List<String> codesUpper,
            Models.PushConfig cfg,
            DiagnosticSession diag
    ) {
        Map<String, IndexRecord> matched = new HashMap<>();
        StringBuilder qSb = new StringBuilder("site:jable.tv (");
        for (int i = 0; i < codesUpper.size(); i++) {
            if (i > 0) qSb.append(" OR ");
            qSb.append('"').append(codesUpper.get(i)).append('"');
        }
        qSb.append(')');
        String query = qSb.toString();

        // 1. Optional official API (Serper / Brave)
        if (hasConfiguredApi(cfg)) {
            EngineQueryResult apiRes = queryConfiguredApi(query, cfg, diag);
            matchHitsAgainstCodes(apiRes.hits, codesUpper, matched);
            if (apiRes.cleanSuccess || matched.size() == codesUpper.size()) {
                return matched;
            }
        }

        // 2. Free engines cascade: Yahoo JP -> Bing -> DDG Lite (fall through whenever unmatched remain)
        EngineQueryResult yahooRes = queryYahooJapan(query, diag);
        matchHitsAgainstCodes(yahooRes.hits, codesUpper, matched);
        if (matched.size() == codesUpper.size()) return matched;

        EngineQueryResult bingRes = queryBingGlobal(query, diag);
        matchHitsAgainstCodes(bingRes.hits, codesUpper, matched);
        if (matched.size() == codesUpper.size()) return matched;

        if (matched.isEmpty()) {
            EngineQueryResult ddgRes = queryDuckDuckGoLite(query, diag);
            matchHitsAgainstCodes(ddgRes.hits, codesUpper, matched);
        }

        return matched;
    }

    /**
     * Queries search indexes for a single code with strict fallback across all engines
     * whenever the previous engine returned NO valid hit (not only on exception!).
     * Returns null if NO clean engine succeeded (itemOk == false) so transient blocks
     * / CAPTCHAs / cn.bing.com hijacks are NEVER cached as verified=false.
     */
    private static IndexRecord querySingleCode(
            String codeUpper,
            Models.PushConfig cfg,
            DiagnosticSession diag
    ) {
        String codeLower = codeUpper.toLowerCase(Locale.US);
        boolean itemOk = false;

        // 0. Optional official API (Serper.dev or Brave Search API)
        if (hasConfiguredApi(cfg)) {
            String qApi = "site:jable.tv \"" + codeUpper + "\"";
            EngineQueryResult apiRes = queryConfiguredApi(qApi, cfg, diag);
            if (apiRes.cleanSuccess) itemOk = true;
            IndexRecord hit = pickBestForCode(apiRes.hits, codeUpper);
            if (hit != null) return hit;

            if (apiRes.cleanSuccess) {
                // Broaden without quotes in case punctuation indexing differs
                String qApi2 = "site:jable.tv " + codeUpper;
                EngineQueryResult apiRes2 = queryConfiguredApi(qApi2, cfg, diag);
                if (apiRes2.cleanSuccess) itemOk = true;
                IndexRecord hit2 = pickBestForCode(apiRes2.hits, codeUpper);
                if (hit2 != null) return hit2;
                // API answered cleanly twice with 0 hits -> trustworthy miss without hammering free engines
                IndexRecord miss = new IndexRecord();
                miss.verified = false;
                miss.checkedAtMs = System.currentTimeMillis();
                return miss;
            }
            // API failed -> fall back automatically to free engines below
        }

        // 1. Yahoo Japan (Google index): inurl:<code> then plain code (covers both /videos/ and /s0/videos/)
        EngineQueryResult y1 = queryYahooJapan("site:jable.tv inurl:" + codeLower, diag);
        if (y1.cleanSuccess) itemOk = true;
        IndexRecord h1 = pickBestForCode(y1.hits, codeUpper);
        if (h1 != null) return h1;

        if (!y1.blockedOrChallenged) {
            sleepQuiet(60);
            EngineQueryResult y2 = queryYahooJapan("site:jable.tv \"" + codeUpper + "\"", diag);
            if (y2.cleanSuccess) itemOk = true;
            IndexRecord h2 = pickBestForCode(y2.hits, codeUpper);
            if (h2 != null) return h2;
        }

        // 2. Fallback: Bing Global (triggered whenever Yahoo returned NO valid hit!)
        EngineQueryResult b1 = queryBingGlobal("site:jable.tv \"" + codeUpper + "\"", diag);
        if (b1.cleanSuccess) itemOk = true;
        IndexRecord hb = pickBestForCode(b1.hits, codeUpper);
        if (hb != null) return hb;

        // 3. Fallback: DuckDuckGo Lite POST (triggered whenever both Yahoo & Bing returned NO valid hit!)
        EngineQueryResult d1 = queryDuckDuckGoLite("site:jable.tv \"" + codeUpper + "\"", diag);
        if (d1.cleanSuccess) itemOk = true;
        IndexRecord hd = pickBestForCode(d1.hits, codeUpper);
        if (hd != null) return hd;

        // Never cache verified=false if no clean engine answered!
        if (!itemOk) {
            return null;
        }

        IndexRecord miss = new IndexRecord();
        miss.verified = false;
        miss.checkedAtMs = System.currentTimeMillis();
        return miss;
    }

    private static boolean hasConfiguredApi(Models.PushConfig cfg) {
        if (cfg == null || cfg.searchApiKey == null || cfg.searchApiKey.trim().isEmpty()) return false;
        return "serper".equalsIgnoreCase(cfg.searchApiProvider)
                || "brave".equalsIgnoreCase(cfg.searchApiProvider);
    }

    private static EngineQueryResult queryConfiguredApi(String query, Models.PushConfig cfg, DiagnosticSession diag) {
        if ("serper".equalsIgnoreCase(cfg.searchApiProvider)) {
            return querySerperApi(cfg.searchApiKey.trim(), query, diag);
        }
        return queryBraveApi(cfg.searchApiKey.trim(), query, diag);
    }

    private static EngineQueryResult querySerperApi(String apiKey, String query, DiagnosticSession diag) {
        EngineQueryResult res = new EngineQueryResult();
        try {
            JSONObject payload = new JSONObject();
            payload.put("q", query);
            payload.put("num", 10);
            payload.put("gl", "us");
            payload.put("hl", "zh-tw");

            Request req = new Request.Builder()
                    .url("https://google.serper.dev/search")
                    .post(RequestBody.create(payload.toString(), JSON_TYPE))
                    .header("X-API-KEY", apiKey)
                    .header("User-Agent", UA)
                    .build();

            try (Response resp = HTTP.newCall(req).execute()) {
                res.statusCode = resp.code();
                String body = resp.body() != null ? resp.body().string() : "";
                if (!resp.isSuccessful()) {
                    res.error = "Serper HTTP " + resp.code();
                    if (diag != null) {
                        diag.serperErr.incrementAndGet();
                        diag.lastApiError = res.error;
                    }
                    return res;
                }
                JSONObject root = new JSONObject(body);
                res.cleanSuccess = true;
                if (diag != null) diag.serperOk.incrementAndGet();
                JSONArray organic = root.optJSONArray("organic");
                if (organic != null) {
                    for (int i = 0; i < organic.length(); i++) {
                        JSONObject item = organic.optJSONObject(i);
                        if (item == null) continue;
                        String link = item.optString("link", "");
                        String title = item.optString("title", "");
                        String snippet = item.optString("snippet", "");
                        String apiDate = item.optString("date", "");
                        String slug = extractFirstJableSlug(link);
                        if (slug == null) slug = extractFirstJableSlug(snippet);
                        if (slug != null) {
                            SearchHit h = new SearchHit();
                            h.slug = slug;
                            h.url = "https://jable.tv/videos/" + slug + "/";
                            h.rawLink = link;
                            h.title = cleanHtmlText(title);
                            h.snippet = cleanHtmlText(snippet);
                            h.apiDate = apiDate;
                            res.hits.add(h);
                        }
                    }
                }
            }
        } catch (Exception e) {
            res.error = "Serper: " + e.getMessage();
            if (diag != null) {
                diag.serperErr.incrementAndGet();
                diag.lastApiError = res.error;
            }
        }
        return res;
    }

    private static EngineQueryResult queryBraveApi(String apiKey, String query, DiagnosticSession diag) {
        EngineQueryResult res = new EngineQueryResult();
        try {
            String url = "https://api.search.brave.com/res/v1/web/search?q="
                    + urlEncode(query) + "&safesearch=off&count=10";
            Request req = new Request.Builder()
                    .url(url)
                    .header("Accept", "application/json")
                    .header("X-Subscription-Token", apiKey)
                    .header("User-Agent", UA)
                    .build();

            try (Response resp = HTTP.newCall(req).execute()) {
                res.statusCode = resp.code();
                String body = resp.body() != null ? resp.body().string() : "";
                if (!resp.isSuccessful()) {
                    res.error = "Brave HTTP " + resp.code();
                    if (diag != null) {
                        diag.braveErr.incrementAndGet();
                        diag.lastApiError = res.error;
                    }
                    return res;
                }
                JSONObject root = new JSONObject(body);
                res.cleanSuccess = true;
                if (diag != null) diag.braveOk.incrementAndGet();
                JSONObject web = root.optJSONObject("web");
                JSONArray results = web != null ? web.optJSONArray("results") : null;
                if (results != null) {
                    for (int i = 0; i < results.length(); i++) {
                        JSONObject item = results.optJSONObject(i);
                        if (item == null) continue;
                        String link = item.optString("url", "");
                        String title = item.optString("title", "");
                        String desc = item.optString("description", "");
                        String apiDate = item.optString("page_age", "");
                        if (apiDate.isEmpty()) apiDate = item.optString("age", "");
                        String slug = extractFirstJableSlug(link);
                        if (slug == null) slug = extractFirstJableSlug(desc);
                        if (slug != null) {
                            SearchHit h = new SearchHit();
                            h.slug = slug;
                            h.url = "https://jable.tv/videos/" + slug + "/";
                            h.rawLink = link;
                            h.title = cleanHtmlText(title);
                            h.snippet = cleanHtmlText(desc);
                            h.apiDate = apiDate;
                            res.hits.add(h);
                        }
                    }
                }
            }
        } catch (Exception e) {
            res.error = "Brave: " + e.getMessage();
            if (diag != null) {
                diag.braveErr.incrementAndGet();
                diag.lastApiError = res.error;
            }
        }
        return res;
    }

    private static EngineQueryResult queryYahooJapan(String query, DiagnosticSession diag) {
        EngineQueryResult res = new EngineQueryResult();
        try {
            HttpMeta meta = httpGetMeta("https://search.yahoo.co.jp/search?p=" + urlEncode(query), "");
            res.statusCode = meta.statusCode;
            if (meta.statusCode != 200 || isChallengeOrBlocked(meta.finalHost, meta.body, meta.statusCode)) {
                res.blockedOrChallenged = true;
                if (diag != null) diag.yahooBlocked.incrementAndGet();
                return res;
            }
            if (meta.body == null || !meta.body.toLowerCase(Locale.US).contains("yahoo")) {
                res.blockedOrChallenged = true;
                if (diag != null) diag.yahooBlocked.incrementAndGet();
                return res;
            }
            res.cleanSuccess = true;
            if (diag != null) diag.yahooOk.incrementAndGet();
            res.hits = parseYahooHits(meta.body);
        } catch (Exception e) {
            res.error = e.getMessage();
            res.blockedOrChallenged = true;
            if (diag != null) diag.yahooBlocked.incrementAndGet();
        }
        return res;
    }

    private static EngineQueryResult queryBingGlobal(String query, DiagnosticSession diag) {
        EngineQueryResult res = new EngineQueryResult();
        String cookie = "SRCHHPGUSR=SRCHLANG=en&ADLT=OFF&NRSLT=20; _EDGE_S=mkt=en-us&F=1";
        String enc = urlEncode(query);
        boolean cnRedirected = false;

        // Try Bing RSS first (lightweight & rarely JS-challenged), falling back to global.bing.com on cn redirect
        String[] rssHosts = {"www.bing.com", "global.bing.com"};
        for (String host : rssHosts) {
            try {
                HttpMeta rss = httpGetMeta(
                        "https://" + host + "/search?format=rss&adlt=off&mkt=en-US&ensearch=1&cc=US&setlang=en&q=" + enc,
                        cookie
                );
                res.statusCode = rss.statusCode;
                if (isBingCnHijacked(rss.finalHost, rss.body)) {
                    cnRedirected = true;
                    continue;
                }
                if (rss.statusCode == 200 && rss.body != null
                        && rss.body.toLowerCase(Locale.US).contains("<channel")
                        && !isChallengeOrBlocked(rss.finalHost, rss.body, rss.statusCode)) {
                    List<SearchHit> parsed = parseBingRssHits(rss.body);
                    if (!parsed.isEmpty()) {
                        res.cleanSuccess = true;
                        res.hits = parsed;
                        if (diag != null) diag.bingOk.incrementAndGet();
                        return res;
                    }
                    if ("www.bing.com".equals(host)) {
                        res.cleanSuccess = true;
                        break;
                    }
                }
            } catch (Exception ignored) {
            }
        }

        // Bing HTML (with u=a1 Base64 redirect decoding + global.bing.com fallback)
        String[] htmlHosts = cnRedirected ? new String[]{"global.bing.com"} : new String[]{"www.bing.com", "global.bing.com"};
        for (String host : htmlHosts) {
            try {
                HttpMeta html = httpGetMeta(
                        "https://" + host + "/search?adlt=off&mkt=en-US&ensearch=1&cc=US&setlang=en&q=" + enc,
                        cookie
                );
                res.statusCode = html.statusCode;
                if (isBingCnHijacked(html.finalHost, html.body)) {
                    cnRedirected = true;
                    continue;
                }
                if (html.statusCode != 200 || isChallengeOrBlocked(html.finalHost, html.body, html.statusCode)) {
                    res.blockedOrChallenged = true;
                    continue;
                }
                if (html.body != null && html.body.toLowerCase(Locale.US).contains("bing")) {
                    List<SearchHit> parsed = parseBingHtmlHits(html.body);
                    if (!parsed.isEmpty()) {
                        res.cleanSuccess = true;
                        res.hits = parsed;
                        if (diag != null) diag.bingOk.incrementAndGet();
                        return res;
                    }
                    if (!cnRedirected && "www.bing.com".equals(host)) {
                        res.cleanSuccess = true;
                        if (diag != null) diag.bingOk.incrementAndGet();
                        return res;
                    }
                }
            } catch (Exception e) {
                res.error = e.getMessage();
            }
        }

        if (cnRedirected) {
            res.bingCnHijacked = true;
            res.blockedOrChallenged = true;
            res.cleanSuccess = false;
            if (diag != null) diag.bingCnRedirect.incrementAndGet();
        } else if (!res.cleanSuccess) {
            res.blockedOrChallenged = true;
            if (diag != null) diag.bingBlocked.incrementAndGet();
        }
        return res;
    }

    private static EngineQueryResult queryDuckDuckGoLite(String query, DiagnosticSession diag) {
        EngineQueryResult res = new EngineQueryResult();
        try {
            FormBody form = new FormBody.Builder()
                    .add("q", query)
                    .add("kp", "-2")
                    .build();
            Request req = new Request.Builder()
                    .url("https://lite.duckduckgo.com/lite/")
                    .post(form)
                    .header("User-Agent", UA)
                    .header("Referer", "https://lite.duckduckgo.com/")
                    .header("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8")
                    .header("Accept-Language", "en-US,en;q=0.9,zh-TW;q=0.8")
                    .build();
            try (Response resp = HTTP.newCall(req).execute()) {
                res.statusCode = resp.code();
                String finalHost = resp.request().url().host();
                String body = resp.body() != null ? resp.body().string() : "";
                if (resp.code() == 202 || resp.code() != 200 || isChallengeOrBlocked(finalHost, body, resp.code())) {
                    res.blockedOrChallenged = true;
                    if (diag != null) diag.ddgBlocked.incrementAndGet();
                    return res;
                }
                if (body.toLowerCase(Locale.US).contains("duckduckgo")) {
                    res.cleanSuccess = true;
                    res.hits = parseDdgLiteHits(body);
                    if (diag != null) diag.ddgOk.incrementAndGet();
                    return res;
                }
                res.blockedOrChallenged = true;
                if (diag != null) diag.ddgBlocked.incrementAndGet();
            }
        } catch (Exception e) {
            res.error = e.getMessage();
            res.blockedOrChallenged = true;
            if (diag != null) diag.ddgBlocked.incrementAndGet();
        }
        return res;
    }

    private static boolean isBingCnHijacked(String finalHost, String body) {
        if (finalHost != null && finalHost.toLowerCase(Locale.US).contains("cn.bing.com")) {
            return true;
        }
        if (body != null && body.length() < 80000) {
            String low = body.toLowerCase(Locale.US);
            if (low.contains("cn.bing.com/search") || low.contains("beian.miit.gov.cn")) {
                return true;
            }
        }
        return false;
    }

    private static boolean isChallengeOrBlocked(String finalHost, String html, int statusCode) {
        if (statusCode == 202 || statusCode == 403 || statusCode == 429 || statusCode == 503) {
            return true;
        }
        if (finalHost != null) {
            String h = finalHost.toLowerCase(Locale.US);
            if (h.contains("cn.bing.com") || h.contains("sorry.google")) return true;
        }
        if (html == null || html.trim().isEmpty()) return true;
        String low = html.toLowerCase(Locale.US);
        String[] markers = {
                "verify you are human", "are you a robot", "unusual traffic",
                "sorry/index", "g-recaptcha", "hcaptcha", "cf-challenge",
                "challenge-platform", "anomaly.js", "bot protection",
                "too many requests", "please complete the captcha",
                "access denied", "安全验证", "人机验证",
                "申し訳ありません", "画像に表示されている文字を入力", "bots using duckduckgo"
        };
        for (String m : markers) {
            if (low.contains(m)) return true;
        }
        return false;
    }

    /**
     * Decodes Bing's u=a1... URL-safe Base64 redirect links and DuckDuckGo's uddg= links.
     */
    static String decodeRedirectUrl(String raw) {
        if (raw == null || raw.trim().isEmpty()) return "";
        String s = Html.fromHtml(raw, Html.FROM_HTML_MODE_LEGACY).toString().trim();

        Matcher mU = RX_BING_U_PARAM.matcher(s);
        if (mU.find()) {
            try {
                String token = mU.group(1);
                String b64 = token.substring(2).replace('-', '+').replace('_', '/');
                int mod = b64.length() % 4;
                if (mod > 0) {
                    StringBuilder pad = new StringBuilder(b64);
                    for (int i = 0; i < 4 - mod; i++) pad.append('=');
                    b64 = pad.toString();
                }
                byte[] decodedBytes = Base64.decode(b64, Base64.DEFAULT);
                String dec = new String(decodedBytes, StandardCharsets.UTF_8).trim();
                if (dec.startsWith("http://") || dec.startsWith("https://")) {
                    return dec;
                }
            } catch (Exception ignored) {
            }
        }

        Matcher mDdg = RX_DDG_UDDG.matcher(s);
        if (mDdg.find()) {
            try {
                String dec = URLDecoder.decode(mDdg.group(1), StandardCharsets.UTF_8.name());
                if (dec.startsWith("http://") || dec.startsWith("https://")) {
                    return dec;
                }
            } catch (Exception ignored) {
            }
        }

        if (s.contains("%2F") || s.contains("%2f")) {
            try {
                String dec = URLDecoder.decode(s, StandardCharsets.UTF_8.name());
                String lowDec = dec.toLowerCase(Locale.US);
                if (lowDec.contains("jable.tv/videos/") || lowDec.contains("jable.tv/s")) {
                    return dec;
                }
            } catch (Exception ignored) {
            }
        }

        return s;
    }

    private static List<String> extractAllJableSlugs(String text) {
        List<String> slugs = new ArrayList<>();
        if (text == null || text.isEmpty()) return slugs;

        // Decode any Bing u=a1 or DDG uddg redirect parameters embedded in the block
        Matcher uM = RX_BING_U_PARAM.matcher(text);
        while (uM.find()) {
            String decoded = decodeRedirectUrl("?u=" + uM.group(1));
            addSlugsFromPlainText(decoded, slugs);
        }
        Matcher ddgM = RX_DDG_UDDG.matcher(text);
        while (ddgM.find()) {
            String decoded = decodeRedirectUrl("?uddg=" + ddgM.group(1));
            addSlugsFromPlainText(decoded, slugs);
        }
        addSlugsFromPlainText(text, slugs);
        return slugs;
    }

    private static void addSlugsFromPlainText(String text, List<String> out) {
        if (text == null || text.isEmpty()) return;
        Matcher m = RX_JABLE_URL.matcher(text);
        while (m.find()) {
            String slug = trimSlug(m.group(1));
            if (!slug.isEmpty()) out.add(slug);
        }
        Matcher em = RX_JABLE_ENCODED_URL.matcher(text);
        while (em.find()) {
            String raw = em.group(1);
            try {
                raw = URLDecoder.decode(raw, StandardCharsets.UTF_8.name());
            } catch (Exception ignored) {
            }
            int slash = raw.indexOf('/');
            if (slash > 0) raw = raw.substring(0, slash);
            String slug = trimSlug(raw);
            if (!slug.isEmpty()) out.add(slug);
        }
        Matcher bm = RX_JABLE_BARE_PATH.matcher(text);
        while (bm.find()) {
            String slug = trimSlug(bm.group(1));
            if (!slug.isEmpty()) out.add(slug);
        }
    }

    private static String extractFirstJableSlug(String text) {
        if (text == null || text.isEmpty()) return null;
        String decoded = decodeRedirectUrl(text);
        List<String> slugs = new ArrayList<>();
        addSlugsFromPlainText(decoded, slugs);
        if (slugs.isEmpty() && !decoded.equals(text)) {
            addSlugsFromPlainText(text, slugs);
        }
        return slugs.isEmpty() ? null : slugs.get(0);
    }

    private static String trimSlug(String s) {
        if (s == null) return "";
        String t = s.trim();
        while (t.endsWith("-") || t.endsWith("_")) t = t.substring(0, t.length() - 1);
        return t;
    }

    private static List<SearchHit> parseYahooHits(String html) {
        List<SearchHit> hits = new ArrayList<>();
        if (html == null || html.isEmpty()) return hits;

        Matcher cardM = RX_YAHOO_CARD.matcher(html);
        while (cardM.find()) {
            String card = cardM.group();
            List<String> slugs = extractAllJableSlugs(card);
            if (slugs.isEmpty()) continue;

            String title = "";
            Matcher h3M = RX_H3.matcher(card);
            if (h3M.find()) title = cleanHtmlText(h3M.group(1));
            else {
                Matcher h2M = RX_H2.matcher(card);
                if (h2M.find()) title = cleanHtmlText(h2M.group(1));
            }
            String snippet = "";
            Matcher sM = RX_YAHOO_SUM.matcher(card);
            if (sM.find()) snippet = cleanHtmlText(sM.group(1));
            else {
                Matcher pM = RX_P.matcher(card);
                if (pM.find()) snippet = cleanHtmlText(pM.group(1));
            }
            for (String slug : slugs) {
                SearchHit h = new SearchHit();
                h.slug = slug;
                h.url = "https://jable.tv/videos/" + slug + "/";
                h.title = title;
                h.snippet = snippet;
                hits.add(h);
            }
        }

        if (hits.isEmpty()) {
            for (String slug : extractAllJableSlugs(html)) {
                SearchHit h = new SearchHit();
                h.slug = slug;
                h.url = "https://jable.tv/videos/" + slug + "/";
                hits.add(h);
            }
        }
        return hits;
    }

    private static List<SearchHit> parseBingRssHits(String xml) {
        List<SearchHit> hits = new ArrayList<>();
        if (xml == null || xml.isEmpty()) return hits;
        Matcher m = RX_RSS_ITEM.matcher(xml);
        while (m.find()) {
            String block = m.group(1);
            String link = firstGroup(RX_RSS_LINK, block);
            String title = cleanHtmlText(firstGroup(RX_RSS_TITLE, block));
            String desc = cleanHtmlText(firstGroup(RX_RSS_DESC, block));
            String slug = extractFirstJableSlug(link);
            if (slug == null) slug = extractFirstJableSlug(desc);
            if (slug == null) slug = extractFirstJableSlug(title);
            if (slug != null) {
                SearchHit h = new SearchHit();
                h.slug = slug;
                h.url = "https://jable.tv/videos/" + slug + "/";
                h.title = title;
                h.snippet = desc;
                hits.add(h);
            }
        }
        return hits;
    }

    private static List<SearchHit> parseBingHtmlHits(String html) {
        List<SearchHit> hits = new ArrayList<>();
        if (html == null || html.isEmpty()) return hits;

        Matcher cardM = RX_BING_CARD.matcher(html);
        while (cardM.find()) {
            String card = cardM.group();
            String href = "";
            String title = "";
            Matcher h2M = RX_BING_H2_LINK.matcher(card);
            if (h2M.find()) {
                href = h2M.group(1);
                title = cleanHtmlText(h2M.group(2));
            }
            String cite = cleanHtmlText(firstGroup(RX_BING_CITE, card));
            String snippet = cleanHtmlText(firstGroup(RX_P, card));

            List<String> slugs = new ArrayList<>();
            String s1 = extractFirstJableSlug(href);
            if (s1 != null) slugs.add(s1);
            String s2 = extractFirstJableSlug(cite);
            if (s2 != null && !slugs.contains(s2)) slugs.add(s2);
            if (slugs.isEmpty()) slugs.addAll(extractAllJableSlugs(card));

            for (String slug : slugs) {
                SearchHit h = new SearchHit();
                h.slug = slug;
                h.url = "https://jable.tv/videos/" + slug + "/";
                h.title = title;
                h.snippet = snippet;
                hits.add(h);
            }
        }

        if (hits.isEmpty()) {
            for (String slug : extractAllJableSlugs(html)) {
                SearchHit h = new SearchHit();
                h.slug = slug;
                h.url = "https://jable.tv/videos/" + slug + "/";
                hits.add(h);
            }
        }
        return hits;
    }

    private static List<SearchHit> parseDdgLiteHits(String html) {
        List<SearchHit> hits = new ArrayList<>();
        if (html == null || html.isEmpty()) return hits;

        List<String> snippets = new ArrayList<>();
        Matcher sm = RX_DDG_LITE_SNIPPET.matcher(html);
        while (sm.find()) {
            snippets.add(cleanHtmlText(sm.group(1)));
        }

        int snipIdx = 0;
        Matcher am = RX_ANCHOR.matcher(html);
        while (am.find()) {
            String attrs = am.group(1);
            if (attrs == null || !attrs.toLowerCase(Locale.US).contains("result-link")) continue;
            Matcher hm = RX_HREF.matcher(attrs);
            if (!hm.find()) continue;
            String href = hm.group(1);
            String title = cleanHtmlText(am.group(2));
            String snip = snipIdx < snippets.size() ? snippets.get(snipIdx) : "";
            snipIdx++;

            String slug = extractFirstJableSlug(href);
            if (slug == null) slug = extractFirstJableSlug(title);
            if (slug == null) slug = extractFirstJableSlug(snip);
            if (slug != null) {
                SearchHit h = new SearchHit();
                h.slug = slug;
                h.url = "https://jable.tv/videos/" + slug + "/";
                h.title = title;
                h.snippet = snip;
                hits.add(h);
            }
        }

        // Fallback to DDG HTML card parsing or raw scan
        if (hits.isEmpty()) {
            Matcher cm = RX_DDG_CARD.matcher(html);
            while (cm.find()) {
                String card = cm.group();
                List<String> slugs = extractAllJableSlugs(card);
                if (slugs.isEmpty()) continue;
                String title = cleanHtmlText(firstGroup(RX_H2, card));
                String snip = cleanHtmlText(firstGroup(RX_P, card));
                for (String slug : slugs) {
                    SearchHit h = new SearchHit();
                    h.slug = slug;
                    h.url = "https://jable.tv/videos/" + slug + "/";
                    h.title = title;
                    h.snippet = snip;
                    hits.add(h);
                }
            }
        }
        if (hits.isEmpty()) {
            for (String slug : extractAllJableSlugs(html)) {
                SearchHit h = new SearchHit();
                h.slug = slug;
                h.url = "https://jable.tv/videos/" + slug + "/";
                hits.add(h);
            }
        }
        return hits;
    }

    private static String firstGroup(Pattern p, String s) {
        if (s == null || s.isEmpty()) return "";
        Matcher m = p.matcher(s);
        return m.find() ? m.group(1) : "";
    }

    private static class Candidate {
        int priority;
        String url;
        String title;
        String snippet;
        boolean hasChineseSub;
        boolean isChinesePage;
        PublishInfo publishInfo;
    }

    private static void matchHitsAgainstCodes(
            List<SearchHit> hits,
            List<String> codesUpper,
            Map<String, IndexRecord> out
    ) {
        if (hits == null || hits.isEmpty()) return;
        for (String code : codesUpper) {
            IndexRecord rec = pickBestForCode(hits, code);
            if (rec != null) {
                IndexRecord prev = out.get(code);
                if (prev == null || (rec.hasChineseSub && !prev.hasChineseSub)) {
                    out.put(code, rec);
                } else if (prev.jablePublishedMs == 0L && rec.jablePublishedMs > 0L) {
                    prev.jablePublishedMs = rec.jablePublishedMs;
                    prev.jablePublishedText = rec.jablePublishedText;
                }
            }
        }
    }

    private static IndexRecord pickBestForCode(List<SearchHit> hits, String codeUpper) {
        if (hits == null || hits.isEmpty() || codeUpper == null || codeUpper.isEmpty()) return null;
        String codeLower = codeUpper.toLowerCase(Locale.US);
        Candidate best = null;
        PublishInfo mergedPublish = null;
        long now = System.currentTimeMillis();

        for (SearchHit h : hits) {
            if (h == null || h.slug == null || h.slug.isEmpty()) continue;
            String slugLower = h.slug.toLowerCase(Locale.US);
            int prio = slugPriority(slugLower, codeLower);
            if (prio == Integer.MAX_VALUE) continue;

            // Extract Jable publish timestamp from RAW snippet + apiDate BEFORE cleanJableSnippet strips it!
            PublishInfo pi = extractJablePublishInfo(h.snippet, h.apiDate, now);
            if (pi != null && (mergedPublish == null || pi.confidence > mergedPublish.confidence)) {
                mergedPublish = pi;
            }

            Candidate c = new Candidate();
            c.priority = prio;
            c.url = "https://jable.tv/videos/" + h.slug + "/";
            c.title = cleanJableTitle(h.title, codeUpper);
            c.snippet = cleanJableSnippet(h.snippet, codeUpper, c.title);
            c.hasChineseSub = (prio == 1)
                    || containsChineseSubHint(h.title)
                    || containsChineseSubHint(h.snippet);
            String rl = h.rawLink != null ? h.rawLink.toLowerCase(Locale.US) : "";
            c.isChinesePage = !(rl.contains("en.jable.tv") || rl.contains("lang=en"));
            c.publishInfo = pi;

            if (isBetter(c, best)) {
                best = c;
            }
        }

        if (best == null) return null;
        PublishInfo finalPub = best.publishInfo;
        if (mergedPublish != null && (finalPub == null || mergedPublish.confidence > finalPub.confidence)) {
            finalPub = mergedPublish;
        }

        IndexRecord rec = new IndexRecord();
        rec.verified = true;
        rec.url = best.url;
        rec.title = best.title;
        rec.snippet = best.snippet;
        rec.hasChineseSub = best.hasChineseSub;
        if (finalPub != null) {
            rec.jablePublishedText = finalPub.displayText;
            rec.jablePublishedMs = finalPub.estimatedPublishMs;
        }
        rec.checkedAtMs = now;
        return rec;
    }

    private static boolean isBetter(Candidate a, Candidate b) {
        if (b == null) return true;
        if (a.priority != b.priority) return a.priority < b.priority;
        if (a.hasChineseSub != b.hasChineseSub) return a.hasChineseSub;
        int scoreA = (a.title.isEmpty() ? 0 : 2) + (a.snippet.isEmpty() ? 0 : 1)
                + (a.publishInfo != null ? 3 : 0) + (a.isChinesePage ? 2 : 0);
        int scoreB = (b.title.isEmpty() ? 0 : 2) + (b.snippet.isEmpty() ? 0 : 1)
                + (b.publishInfo != null ? 3 : 0) + (b.isChinesePage ? 2 : 0);
        return scoreA > scoreB;
    }

    /**
     * Strict slug verification supporting '-' and '_' separators and -c/-c1/-c2/-ch/-cn/-uc sub variants:
     *   1 -> Chinese-subbed variant (code-c, code-c1, code-c2, code-ch, code-cn, code-uc, code_c, etc.)
     *   2 -> Exact video code (code)
     *   3 -> Other known Jable suffix (code-u, code-1, code-2, code-hd, code-r, code-v2, etc.)
     *   Integer.MAX_VALUE -> Not a match
     */
    static int slugPriority(String slugLower, String codeLower) {
        if (slugLower == null || codeLower == null || slugLower.isEmpty() || codeLower.isEmpty()) {
            return Integer.MAX_VALUE;
        }
        String normSlug = slugLower.replace('_', '-');
        String normCode = codeLower.replace('_', '-');
        if (normSlug.equals(normCode)) {
            return 2;
        }
        String prefix = normCode + "-";
        if (!normSlug.startsWith(prefix)) {
            return Integer.MAX_VALUE;
        }
        String suffix = normSlug.substring(prefix.length());
        if (suffix.isEmpty()) return Integer.MAX_VALUE;

        if (suffix.matches("^(?:c\\d*|ch|cn|uc|chinese|sub)(?:-\\d+)?$")) {
            return 1;
        }
        if (suffix.matches("^(?:u|r|hd|4k|8k|v\\d+|\\d{1,2}|[a-z]{1,2}\\d?)$")) {
            return 3;
        }
        return Integer.MAX_VALUE;
    }

    private static boolean containsChineseSubHint(String text) {
        if (text == null || text.isEmpty()) return false;
        return text.contains("中文字幕")
                || text.contains("中国語字幕")
                || text.contains("中國語字幕")
                || text.contains("中字");
    }

    private static String cleanJableTitle(String rawTitle, String codeUpper) {
        if (rawTitle == null) return "";
        String t = rawTitle.trim();
        t = t.replaceAll("(?i)\\s*[-|–—]\\s*Jable\\.TV.*$", "").trim();
        t = t.replaceAll("(?i)\\s*Jable\\.TV.*$", "").trim();
        t = t.replaceAll("(?i)^" + Pattern.quote(codeUpper) + "(?:[-_][a-z0-9]+)?\\s*[:：\\-–—]?\\s*", "").trim();
        return t;
    }

    private static String cleanJableSnippet(String rawSnippet, String codeUpper, String cleanedTitle) {
        if (rawSnippet == null || rawSnippet.isEmpty()) return "";
        String s = rawSnippet.trim();
        s = s.replaceAll("^\\d+\\s*[日天週周個月月年]+前\\s*[-·•]?\\s*", "").trim();
        s = s.replaceAll("https?://\\S+", "");
        s = s.replaceAll("//[^\\s]+裸聊[^\\n]*", "");
        s = s.replaceAll("Copyright\\s*©?\\s*\\d{4}\\s*Jable\\.TV.*$", "");
        s = s.replaceAll("(?i)Jable\\.TV\\s*(?:免費高清AV在線看|免费高清AV在线看|AV在線看)?", "");
        s = s.replaceAll("Premium\\s*Sex⭐?\\s*\\d*", "");
        s = s.replaceAll("問題(?:回報|フィードバック).*$", "");
        s = s.replaceAll("広告宣伝.*$", "");
        s = s.replaceAll("\\b\\d{1,2}:\\d{2}:\\d{2}\\b", "");
        s = s.replaceAll("\\b\\d+\\s*(?:天|日|週|周|個?月|ヶ月|年)前\\s*(?:\\d{1,3}(?:\\s+\\d{3})*)?", "");
        s = s.replaceAll("(?i)^" + Pattern.quote(codeUpper) + "(?:[-_][a-z0-9]+)?\\s*[:：\\-–—]?\\s*", "").trim();

        if (cleanedTitle != null && !cleanedTitle.isEmpty()) {
            String titlePrefix = cleanedTitle.replaceAll("[.…]+$", "").trim();
            if (titlePrefix.length() >= 8 && s.startsWith(titlePrefix)) {
                s = s.substring(titlePrefix.length()).replaceAll("^[.…\\s·•。,-]+", "").trim();
            }
        }

        s = s.replaceAll("\\s{2,}", " ").replaceAll("^[.·•\\s,-]+", "").trim();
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

    private static class HttpMeta {
        int statusCode;
        String finalHost = "";
        String body = "";
    }

    private static HttpMeta httpGetMeta(String url, String cookie) throws Exception {
        Request.Builder rb = new Request.Builder()
                .url(url)
                .header("User-Agent", UA)
                .header("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8")
                .header("Accept-Language", "zh-TW,zh;q=0.9,ja-JP;q=0.8,en;q=0.6");
        if (cookie != null && !cookie.isEmpty()) {
            rb.header("Cookie", cookie);
        }
        HttpMeta meta = new HttpMeta();
        try (Response resp = HTTP.newCall(rb.build()).execute()) {
            meta.statusCode = resp.code();
            meta.finalHost = resp.request().url().host();
            meta.body = resp.body() != null ? resp.body().string() : "";
        }
        return meta;
    }

    private static void sleepQuiet(long ms) {
        try {
            Thread.sleep(ms);
        } catch (InterruptedException ignored) {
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
