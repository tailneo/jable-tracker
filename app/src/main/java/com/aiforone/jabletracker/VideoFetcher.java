package com.aiforone.jabletracker;

import android.content.Context;
import android.text.Html;

import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Calendar;
import java.util.Collections;
import java.util.Comparator;
import java.util.Date;
import java.util.HashMap;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

import okhttp3.OkHttpClient;
import okhttp3.Request;
import okhttp3.Response;

public class VideoFetcher {

    public interface ProgressCallback {
        void onProgress(int done, int total, String actressName);
    }

    public interface StageProgressCallback {
        void onStageProgress(String stage, int done, int total, String detail);
    }

    private static final OkHttpClient HTTP = new OkHttpClient.Builder()
            .connectTimeout(12, TimeUnit.SECONDS)
            .readTimeout(14, TimeUnit.SECONDS)
            .followRedirects(true)
            .build();

    private static final String UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private static final Pattern RX_LI = Pattern.compile("<li\\b[^>]*>[\\s\\S]*?</li>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_CID = Pattern.compile("cid=([a-z0-9_]+)/", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_DMM_TXT = Pattern.compile("<span\\s+class=\"txt\"[^>]*>([\\s\\S]*?)</span>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_IMG_ALT = Pattern.compile("<img[^>]+alt=\"([^\"]+)\"", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_IMG_SRC = Pattern.compile("<img[^>]+src=\"([^\"]+)\"", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_SUBLINK = Pattern.compile("<p\\s+class=\"sublink\"[^>]*>([\\s\\S]*?)</p>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_RELEASE_DATE = Pattern.compile("発売日[：:]\\s*(\\d{4}/\\d{2}/\\d{2})");

    private static final Pattern RX_AVW_ARTICLE = Pattern.compile("<article[^>]*archive-list[\\s\\S]*?</article\\s*>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_AVW_ACTRESS = Pattern.compile("<li\\s+class=\"actress-name\"[^>]*>([\\s\\S]*?)</li>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_AVW_CODE = Pattern.compile("<i\\s+class=\"fa fa-circle-o\"[^>]*></i>\\s*([A-Z0-9-]{4,20})", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_AVW_DATA_SRC = Pattern.compile("data-src=\"([^\"]+)\"", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_AVW_READ_MORE = Pattern.compile("<div\\s+class=\"read-more\"[^>]*><a[^>]+href=\"([^\"]+)\"", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_AVW_EXCERPT = Pattern.compile("<div\\s+class=\"entry-content\"[^>]*>([\\s\\S]*?)</div>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_HTML_TAG = Pattern.compile("<[^>]+>");
    private static final Pattern RX_CID_NORM = Pattern.compile("^(?:[a-z]_\\d+|tk|k\\d+|\\d+)?([a-z]{2,6})0*(\\d{3,4})(?:[a-z]{1,2})?$", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_VALID_CODE = Pattern.compile("^[A-Z]{2,6}-\\d{3,4}$");
    private static final Pattern RX_COMPILATION = Pattern.compile("(ベスト|\\bBEST\\b|総集編|オムニバス|詰め合わせ|コンプリート|\\d{1,2}時間|\\d+名|複数)", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_ROOKIE_CUE = Pattern.compile("(新人|デビュー|DEBUT|初撮り|初登場|専属)", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_SUBLINK_ANCHOR = Pattern.compile("<a\\b[^>]*>([^<]+)</a>", Pattern.CASE_INSENSITIVE);

    private static String httpGet(String url, String cookie) throws Exception {
        Request.Builder rb = new Request.Builder()
                .url(url)
                .header("User-Agent", UA)
                .header("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8")
                .header("Accept-Language", "ja-JP,ja;q=0.9,zh-CN;q=0.8,en;q=0.7");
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

    private static String cleanText(String s) {
        if (s == null || s.isEmpty()) return "";
        String noTags = RX_HTML_TAG.matcher(s).replaceAll(" ");
        String decoded = Html.fromHtml(noTags, Html.FROM_HTML_MODE_LEGACY).toString();
        return decoded.replaceAll("\\s+", " ").trim();
    }

    private static String normalizeCid(String cid) {
        if (cid == null || cid.isEmpty()) return null;
        Matcher m = RX_CID_NORM.matcher(cid.trim().toLowerCase(Locale.US));
        if (!m.matches()) return null;
        String prefix = m.group(1).toUpperCase(Locale.US);
        String num = m.group(2);
        if ("CL".equals(prefix) || "BK".equals(prefix) || "BOD".equals(prefix)) return null;
        return prefix + "-" + num;
    }

    private static boolean actressMatches(String haystack, Models.ActressInfo a) {
        if (haystack == null || haystack.isEmpty()) return false;
        String lowerHay = haystack.toLowerCase(Locale.US);
        if (a.jpName != null && !a.jpName.isEmpty() && lowerHay.contains(a.jpName.toLowerCase(Locale.US))) {
            return true;
        }
        if (a.name != null && !a.name.isEmpty()) {
            String base = a.name.split(" ")[0].trim();
            if (base.length() >= 2 && lowerHay.contains(base.toLowerCase(Locale.US))) {
                return true;
            }
        }
        if ("橋本ありな".equals(a.jpName) && lowerHay.contains("新ありな")) {
            return true;
        }
        return false;
    }

    public static List<Models.VideoItem> fetchForActress(
            Models.ActressInfo actress,
            Set<String> seenSet,
            Models.PushConfig cfg,
            List<String> errorsOut
    ) {
        Map<String, Models.VideoItem> byCode = new LinkedHashMap<>();
        String queryName = (actress.jpName != null && !actress.jpName.trim().isEmpty())
                ? actress.jpName.trim() : actress.name.trim();
        String encoded;
        try {
            encoded = URLEncoder.encode(queryName, StandardCharsets.UTF_8.name());
        } catch (Exception e) {
            encoded = queryName;
        }

        // Source 1: DMM Official DVD Catalog
        try {
            String dmmUrl = "https://www.dmm.co.jp/mono/dvd/-/search/=/searchstr=" + encoded + "/sort=date/";
            String html = httpGet(dmmUrl, "age_check_done=1");
            int added = 0;
            Matcher liM = RX_LI.matcher(html);
            while (liM.find() && added < cfg.maxPerActress * 2) {
                String li = liM.group();
                Matcher cidM = RX_CID.matcher(li);
                if (!cidM.find()) continue;

                String rawCid = cidM.group(1);
                String code = normalizeCid(rawCid);
                if (code == null) continue;

                String sublink = "";
                Matcher subM = RX_SUBLINK.matcher(li);
                if (subM.find()) sublink = cleanText(subM.group(1));

                String title = "";
                Matcher txtM = RX_DMM_TXT.matcher(li);
                if (txtM.find()) title = cleanText(txtM.group(1));
                if (title.isEmpty()) {
                    Matcher altM = RX_IMG_ALT.matcher(li);
                    if (altM.find()) title = cleanText(altM.group(1));
                }

                if (!actressMatches(sublink, actress) && !actressMatches(title, actress)) continue;

                boolean isReserve = li.toLowerCase(Locale.US).contains("statusbox-st-reserve");
                boolean isNewBadge = li.toLowerCase(Locale.US).contains("ico-st-new");
                if (isReserve && !cfg.includeUpcoming) continue;

                String relDate = "";
                Matcher rdM = RX_RELEASE_DATE.matcher(li);
                if (rdM.find()) relDate = rdM.group(1);

                String cover = "";
                Matcher imgM = RX_IMG_SRC.matcher(li);
                if (imgM.find()) {
                    cover = imgM.group(1);
                    if (cover.startsWith("//")) cover = "https:" + cover;
                }

                String lowCid = rawCid.toLowerCase(Locale.US);
                boolean isLimitedDup = lowCid.startsWith("tk") || lowCid.startsWith("k9") || lowCid.startsWith("9");
                if (byCode.containsKey(code)) {
                    if (!isLimitedDup) {
                        Models.VideoItem ex = byCode.get(code);
                        if (!title.isEmpty()) ex.title = title;
                        if (!relDate.isEmpty()) ex.releaseDate = relDate;
                        ex.detailUrl = "https://www.dmm.co.jp/mono/dvd/-/detail/=/cid=" + rawCid + "/";
                    }
                    continue;
                }

                Models.VideoItem item = new Models.VideoItem();
                item.actressRank = actress.rank;
                item.actressName = actress.name;
                item.actressJpName = queryName;
                item.code = code;
                item.title = title;
                item.summary = extractDmmSummary(sublink, actress);
                item.statusTag = isReserve ? "预约" : (isNewBadge ? "新作" : "近期");
                item.releaseDate = !relDate.isEmpty() ? relDate : (isNewBadge ? "最新发售" : "-");
                item.source = "DMM";
                item.detailUrl = "https://www.dmm.co.jp/mono/dvd/-/detail/=/cid=" + rawCid + "/";
                item.coverUrl = cover;
                item.isNew = !seenSet.contains(code);
                byCode.put(code, item);
                added++;
            }
        } catch (Exception ex) {
            if (errorsOut != null) {
                synchronized (errorsOut) {
                    errorsOut.add(actress.name + " DMM: " + ex.getMessage());
                }
            }
        }

        // Source 2: AV-Wiki
        try {
            String avwUrl = "https://av-wiki.net/?s=" + encoded;
            String html = httpGet(avwUrl, "");
            int added = 0;
            Matcher artM = RX_AVW_ARTICLE.matcher(html);
            while (artM.find() && added < cfg.maxPerActress) {
                String art = artM.group();
                Matcher codeM = RX_AVW_CODE.matcher(art);
                if (!codeM.find()) continue;
                String code = codeM.group(1).trim().toUpperCase(Locale.US);
                if (!RX_VALID_CODE.matcher(code).matches()) continue;

                String actText = "";
                Matcher actM = RX_AVW_ACTRESS.matcher(art);
                if (actM.find()) actText = cleanText(actM.group(1));

                String title = "";
                Matcher altM = RX_IMG_ALT.matcher(art);
                if (altM.find()) title = cleanText(altM.group(1));

                if (!actressMatches(actText, actress) && !actressMatches(title, actress)) continue;

                if (byCode.containsKey(code)) {
                    byCode.get(code).source = "DMM+AVWiki";
                    continue;
                }

                String cover = "";
                Matcher dsM = RX_AVW_DATA_SRC.matcher(art);
                if (dsM.find()) cover = dsM.group(1);

                String detail = avwUrl;
                Matcher rmM = RX_AVW_READ_MORE.matcher(art);
                if (rmM.find()) detail = rmM.group(1);

                String excerpt = "";
                Matcher exM = RX_AVW_EXCERPT.matcher(art);
                if (exM.find()) {
                    excerpt = cleanText(exM.group(1));
                    if (excerpt.equals(title)) excerpt = "";
                }

                Models.VideoItem item = new Models.VideoItem();
                item.actressRank = actress.rank;
                item.actressName = actress.name;
                item.actressJpName = queryName;
                item.code = code;
                item.title = title;
                item.summary = excerpt;
                item.statusTag = "新作";
                item.releaseDate = "最新收录";
                item.source = "AVWiki";
                item.detailUrl = detail;
                item.coverUrl = cover;
                item.isNew = !seenSet.contains(code);
                byCode.put(code, item);
                added++;
            }
        } catch (Exception ex) {
            if (errorsOut != null) {
                synchronized (errorsOut) {
                    errorsOut.add(actress.name + " AVWiki: " + ex.getMessage());
                }
            }
        }

        List<Models.VideoItem> res = new ArrayList<>();
        int count = 0;
        for (Models.VideoItem it : byCode.values()) {
            res.add(it);
            if (++count >= cfg.maxPerActress) break;
        }
        return res;
    }

    private static String extractDmmSummary(String sublink, Models.ActressInfo actress) {
        if (sublink == null || sublink.trim().isEmpty()) return "";
        String s = sublink.trim();
        if (actress != null && actress.jpName != null && !actress.jpName.isEmpty()) {
            if (s.equalsIgnoreCase(actress.jpName.trim())) return "";
        }
        return s.length() >= 4 ? s : "";
    }

    public static List<Models.VideoItem> fetchAndEnrich(
            Context ctx,
            WatchlistStore.WatchlistState wl,
            Models.PushConfig cfg,
            StageProgressCallback stageCb,
            List<String> errorsOut
    ) {
        // Stage 1: Fetch candidates from DMM + AV-Wiki
        List<Models.VideoItem> items = fetchAll(
                wl,
                cfg,
                (done, total, name) -> {
                    if (stageCb != null) stageCb.onStageProgress("fetch", done, total, name);
                },
                errorsOut
        );
        return enrichAndSort(ctx, items, cfg, stageCb);
    }

    public static List<Models.VideoItem> fetchRookiesAndEnrich(
            Context ctx,
            WatchlistStore.WatchlistState wl,
            Models.PushConfig cfg,
            StageProgressCallback stageCb,
            List<String> errorsOut
    ) {
        List<Models.VideoItem> items = fetchRookies(
                wl != null ? wl.seenCodes : Collections.emptySet(),
                cfg,
                (done, total, name) -> {
                    if (stageCb != null) stageCb.onStageProgress("fetch", done, total, name);
                },
                errorsOut
        );
        return enrichAndSort(ctx, items, cfg, stageCb);
    }

    private static List<Models.VideoItem> enrichAndSort(
            Context ctx,
            List<Models.VideoItem> items,
            Models.PushConfig cfg,
            StageProgressCallback stageCb
    ) {
        if (items == null || items.isEmpty()) return items != null ? items : new ArrayList<>();

        // Stage 2: Verify Jable public search index (site:jable.tv/videos/) & resolve exact URL (-c, etc.)
        JableIndexVerifier.verifyBatch(
                ctx,
                items,
                (done, total, code) -> {
                    if (stageCb != null) stageCb.onStageProgress("verify", done, total, code);
                }
        );

        // Stage 3: Auto-localize titles & summaries to Simplified Chinese (Trad->Simp + JA->ZH with local cache)
        if (cfg == null || cfg.autoTranslateChinese) {
            List<Models.VideoItem> toLocalize = new ArrayList<>();
            boolean onlyJable = (cfg == null || cfg.onlyJableIndexed);
            for (Models.VideoItem it : items) {
                if (!onlyJable || it.jableVerified) {
                    toLocalize.add(it);
                }
            }
            if (!toLocalize.isEmpty()) {
                TextLocalizer.localizeBatch(
                        ctx,
                        toLocalize,
                        (done, total, code) -> {
                            if (stageCb != null) stageCb.onStageProgress("localize", done, total, code);
                        }
                );
            }
        }

        // Sort: Jable verified first -> new first -> actress rank -> release date desc
        Collections.sort(items, (a, b) -> {
            if (a.jableVerified != b.jableVerified) return a.jableVerified ? -1 : 1;
            if (a.isNew != b.isNew) return a.isNew ? -1 : 1;
            if (a.actressRank != b.actressRank) return Integer.compare(a.actressRank, b.actressRank);
            String da = a.releaseDate != null ? a.releaseDate : "";
            String db = b.releaseDate != null ? b.releaseDate : "";
            return db.compareTo(da);
        });
        return items;
    }

    private static boolean isWithinRookieWindow(String relDate, boolean includeUpcoming, boolean isNewBadge, boolean isReserve) {
        if (isReserve && !includeUpcoming) return false;
        if (relDate != null && !relDate.trim().isEmpty()) {
            try {
                SimpleDateFormat sdf = new SimpleDateFormat("yyyy/MM/dd", Locale.US);
                sdf.setLenient(false);
                Date parsed = sdf.parse(relDate.trim());
                if (parsed != null) {
                    Calendar minCal = Calendar.getInstance();
                    minCal.set(Calendar.HOUR_OF_DAY, 0);
                    minCal.set(Calendar.MINUTE, 0);
                    minCal.set(Calendar.SECOND, 0);
                    minCal.set(Calendar.MILLISECOND, 0);
                    minCal.add(Calendar.DAY_OF_MONTH, -185); // 近半年（约6个月）

                    Calendar maxCal = Calendar.getInstance();
                    maxCal.set(Calendar.HOUR_OF_DAY, 23);
                    maxCal.set(Calendar.MINUTE, 59);
                    maxCal.set(Calendar.SECOND, 59);
                    maxCal.add(Calendar.DAY_OF_MONTH, includeUpcoming ? 45 : 1);

                    return !parsed.before(minCal.getTime()) && !parsed.after(maxCal.getTime());
                }
            } catch (Exception ignored) {
            }
        }
        return isNewBadge || (isReserve && includeUpcoming);
    }

    private static boolean isValidActressName(String name) {
        if (name == null) return false;
        String s = name.trim();
        if (s.length() < 2 || s.length() > 20) return false;
        if (s.contains("----") || "-".equals(s) || "—".equals(s) || s.contains("オムニバス")) return false;
        return true;
    }

    private static String extractRookieActressName(String sublinkHtml, String sublinkText) {
        if (sublinkHtml != null && !sublinkHtml.isEmpty()) {
            Matcher am = RX_SUBLINK_ANCHOR.matcher(sublinkHtml);
            if (am.find()) {
                String cand = cleanText(am.group(1));
                if (isValidActressName(cand)) return cand;
            }
        }
        if (isValidActressName(sublinkText)) return sublinkText.trim();
        return "潜力新人";
    }

    private static List<Models.ActressInfo> getFeaturedRookies() {
        List<Models.ActressInfo> list = new ArrayList<>();
        list.add(new Models.ActressInfo(1, "桐谷エマ", "桐谷エマ", "-"));
        list.add(new Models.ActressInfo(2, "一宮留衣", "一宮るい", "-"));
        return list;
    }

    public static List<Models.VideoItem> fetchRookies(
            Set<String> seenSet,
            Models.PushConfig cfg,
            ProgressCallback progressCb,
            List<String> errorsOut
    ) {
        Map<String, Models.VideoItem> byCode = new LinkedHashMap<>();
        Map<String, Integer> actressCounts = new HashMap<>();
        final int maxRookies = 80;
        int rankCounter = 0;
        boolean includeUpcoming = (cfg == null || cfg.includeUpcoming);

        String encodedRookie;
        try {
            encodedRookie = URLEncoder.encode("新人", StandardCharsets.UTF_8.name());
        } catch (Exception e) {
            encodedRookie = "%E6%96%B0%E4%BA%BA";
        }

        List<Models.ActressInfo> featured = getFeaturedRookies();
        String[][] dmmSources = new String[][]{
                {"FANZA出道人气榜 P1", "https://www.dmm.co.jp/mono/dvd/-/list/=/article=keyword/id=6002/sort=ranking/", "0"},
                {"FANZA出道人气榜 P2", "https://www.dmm.co.jp/mono/dvd/-/list/=/article=keyword/id=6002/sort=ranking/page=2/", "0"},
                {"FANZA出道发售榜 P1", "https://www.dmm.co.jp/mono/dvd/-/list/=/article=keyword/id=6002/sort=date/", "0"},
                {"FANZA出道发售榜 P2", "https://www.dmm.co.jp/mono/dvd/-/list/=/article=keyword/id=6002/sort=date/page=2/", "0"},
                {"FANZA出道发售榜 P3", "https://www.dmm.co.jp/mono/dvd/-/list/=/article=keyword/id=6002/sort=date/page=3/", "0"},
                {"DMM新人检索 P1", "https://www.dmm.co.jp/mono/dvd/-/search/=/searchstr=" + encodedRookie + "/sort=date/", "1"},
                {"DMM新人检索 P2", "https://www.dmm.co.jp/mono/dvd/-/search/=/searchstr=" + encodedRookie + "/sort=date/page=2/", "1"}
        };

        int totalSteps = featured.size() + dmmSources.length + 1;
        int doneSteps = 0;

        // Step 1: Featured spotlight rookies (e.g. 桐谷エマ, 一宮留衣 / 一宮るい)
        Models.PushConfig featuredCfg = new Models.PushConfig();
        featuredCfg.includeUpcoming = includeUpcoming;
        featuredCfg.maxPerActress = 4;
        for (Models.ActressInfo actress : featured) {
            try {
                List<Models.VideoItem> fItems = fetchForActress(actress, seenSet != null ? seenSet : Collections.emptySet(), featuredCfg, errorsOut);
                int kept = 0;
                for (Models.VideoItem it : fItems) {
                    if (kept >= 3 || byCode.size() >= maxRookies) break;
                    String codeKey = it.code.toUpperCase(Locale.US);
                    if (byCode.containsKey(codeKey)) continue;
                    rankCounter++;
                    it.actressRank = rankCounter;
                    it.statusTag = "预约".equals(it.statusTag) ? "新人预约" : "实力新人";
                    it.source = "重点新人";
                    byCode.put(codeKey, it);
                    Integer pc = actressCounts.get(it.actressName);
                    actressCounts.put(it.actressName, pc == null ? 1 : pc + 1);
                    if (it.actressJpName != null && !it.actressJpName.equalsIgnoreCase(it.actressName)) {
                        Integer jpc = actressCounts.get(it.actressJpName);
                        actressCounts.put(it.actressJpName, jpc == null ? 1 : jpc + 1);
                    }
                    kept++;
                }
            } catch (Exception ex) {
                if (errorsOut != null) {
                    synchronized (errorsOut) {
                        errorsOut.add("实力新人/" + actress.name + ": " + ex.getMessage());
                    }
                }
            }
            doneSteps++;
            if (progressCb != null) progressCb.onProgress(doneSteps, totalSteps, actress.name);
        }

        // Step 2: DMM debut rankings & 6-month release pages
        for (String[] src : dmmSources) {
            String srcName = src[0];
            String srcUrl = src[1];
            boolean requireCue = "1".equals(src[2]);
            try {
                String html = httpGet(srcUrl, "age_check_done=1");
                Matcher liM = RX_LI.matcher(html);
                while (liM.find() && byCode.size() < maxRookies) {
                    String li = liM.group();
                    Matcher cidM = RX_CID.matcher(li);
                    if (!cidM.find()) continue;

                    String rawCid = cidM.group(1);
                    String code = normalizeCid(rawCid);
                    if (code == null) continue;

                    String subHtml = "";
                    String sublink = "";
                    Matcher subM = RX_SUBLINK.matcher(li);
                    if (subM.find()) {
                        subHtml = subM.group(1);
                        sublink = cleanText(subHtml);
                    }

                    String title = "";
                    Matcher txtM = RX_DMM_TXT.matcher(li);
                    if (txtM.find()) title = cleanText(txtM.group(1));
                    if (title.isEmpty()) {
                        Matcher altM = RX_IMG_ALT.matcher(li);
                        if (altM.find()) title = cleanText(altM.group(1));
                    }

                    if (RX_COMPILATION.matcher(title).find()) continue;
                    if (requireCue && !RX_ROOKIE_CUE.matcher(title).find()) continue;

                    boolean isReserve = li.toLowerCase(Locale.US).contains("statusbox-st-reserve");
                    boolean isNewBadge = li.toLowerCase(Locale.US).contains("ico-st-new");

                    String relDate = "";
                    Matcher rdM = RX_RELEASE_DATE.matcher(li);
                    if (rdM.find()) relDate = rdM.group(1);

                    if (!isWithinRookieWindow(relDate, includeUpcoming, isNewBadge, isReserve)) {
                        continue;
                    }

                    String actressName = extractRookieActressName(subHtml, sublink);
                    if ("潜力新人".equals(actressName) && !RX_ROOKIE_CUE.matcher(title).find()) {
                        continue;
                    }

                    String cover = "";
                    Matcher imgM = RX_IMG_SRC.matcher(li);
                    if (imgM.find()) {
                        cover = imgM.group(1);
                        if (cover.startsWith("//")) cover = "https:" + cover;
                    }

                    String lowCid = rawCid.toLowerCase(Locale.US);
                    boolean isLimitedDup = lowCid.startsWith("tk") || lowCid.startsWith("k9") || lowCid.startsWith("9");
                    if (byCode.containsKey(code)) {
                        if (!isLimitedDup) {
                            Models.VideoItem ex = byCode.get(code);
                            if (!title.isEmpty()) ex.title = title;
                            if (!relDate.isEmpty()) ex.releaseDate = relDate;
                            if (!cover.isEmpty()) ex.coverUrl = cover;
                            if (!"潜力新人".equals(actressName) && "潜力新人".equals(ex.actressName)) ex.actressName = actressName;
                            ex.detailUrl = "https://www.dmm.co.jp/mono/dvd/-/detail/=/cid=" + rawCid + "/";
                        }
                        continue;
                    }

                    Integer prevCnt = actressCounts.get(actressName);
                    if (!"潜力新人".equals(actressName) && prevCnt != null && prevCnt >= 3) {
                        continue;
                    }

                    rankCounter++;
                    if (!"潜力新人".equals(actressName)) {
                        actressCounts.put(actressName, prevCnt == null ? 1 : prevCnt + 1);
                    }

                    Models.VideoItem item = new Models.VideoItem();
                    item.actressRank = rankCounter;
                    item.actressName = actressName;
                    item.actressJpName = actressName;
                    item.code = code;
                    item.title = title;
                    item.summary = "";
                    item.statusTag = isReserve ? "新人预约" : "实力新人";
                    item.releaseDate = !relDate.isEmpty() ? relDate : (isNewBadge ? "最新出道" : "-");
                    item.source = "DMM新人";
                    item.detailUrl = "https://www.dmm.co.jp/mono/dvd/-/detail/=/cid=" + rawCid + "/";
                    item.coverUrl = cover;
                    item.isNew = seenSet == null || !seenSet.contains(code);
                    byCode.put(code, item);
                }
            } catch (Exception ex) {
                if (errorsOut != null) {
                    synchronized (errorsOut) {
                        errorsOut.add("实力新人/" + srcName + ": " + ex.getMessage());
                    }
                }
            }
            doneSteps++;
            if (progressCb != null) progressCb.onProgress(doneSteps, totalSteps, srcName);
        }

        // Step 3: Supplement from AV-Wiki rookie search if fewer than 25 items
        if (byCode.size() < 25) {
            try {
                String avwUrl = "https://av-wiki.net/?s=" + encodedRookie;
                String html = httpGet(avwUrl, "");
                Matcher artM = RX_AVW_ARTICLE.matcher(html);
                while (artM.find() && byCode.size() < maxRookies) {
                    String art = artM.group();
                    Matcher codeM = RX_AVW_CODE.matcher(art);
                    if (!codeM.find()) continue;
                    String code = codeM.group(1).trim().toUpperCase(Locale.US);
                    if (!RX_VALID_CODE.matcher(code).matches()) continue;

                    String actText = "";
                    Matcher actM = RX_AVW_ACTRESS.matcher(art);
                    if (actM.find()) actText = cleanText(actM.group(1));

                    String title = "";
                    Matcher altM = RX_IMG_ALT.matcher(art);
                    if (altM.find()) title = cleanText(altM.group(1));

                    if (RX_COMPILATION.matcher(title).find()) continue;
                    if (!RX_ROOKIE_CUE.matcher(title).find()) continue;

                    if (byCode.containsKey(code)) {
                        byCode.get(code).source = "DMM+AVWiki新人";
                        continue;
                    }

                    String actressName = isValidActressName(actText) ? actText : "潜力新人";
                    Integer prevCnt = actressCounts.get(actressName);
                    if (!"潜力新人".equals(actressName) && prevCnt != null && prevCnt >= 3) {
                        continue;
                    }

                    String cover = "";
                    Matcher dsM = RX_AVW_DATA_SRC.matcher(art);
                    if (dsM.find()) cover = dsM.group(1);

                    String detail = avwUrl;
                    Matcher rmM = RX_AVW_READ_MORE.matcher(art);
                    if (rmM.find()) detail = rmM.group(1);

                    String excerpt = "";
                    Matcher exM = RX_AVW_EXCERPT.matcher(art);
                    if (exM.find()) {
                        excerpt = cleanText(exM.group(1));
                        if (excerpt.equals(title)) excerpt = "";
                    }

                    rankCounter++;
                    if (!"潜力新人".equals(actressName)) {
                        actressCounts.put(actressName, prevCnt == null ? 1 : prevCnt + 1);
                    }

                    Models.VideoItem item = new Models.VideoItem();
                    item.actressRank = rankCounter;
                    item.actressName = actressName;
                    item.actressJpName = actressName;
                    item.code = code;
                    item.title = title;
                    item.summary = excerpt;
                    item.statusTag = "实力新人";
                    item.releaseDate = "近期出道";
                    item.source = "AVWiki新人";
                    item.detailUrl = detail;
                    item.coverUrl = cover;
                    item.isNew = seenSet == null || !seenSet.contains(code);
                    byCode.put(code, item);
                }
            } catch (Exception ex) {
                if (errorsOut != null) {
                    synchronized (errorsOut) {
                        errorsOut.add("实力新人/AVWiki: " + ex.getMessage());
                    }
                }
            }
        }
        doneSteps++;
        if (progressCb != null) progressCb.onProgress(doneSteps, totalSteps, "实力新人汇总");

        List<Models.VideoItem> result = new ArrayList<>(byCode.values());
        Collections.sort(result, (a, b) -> {
            if (a.isNew != b.isNew) return a.isNew ? -1 : 1;
            if (a.actressRank != b.actressRank) return Integer.compare(a.actressRank, b.actressRank);
            String da = a.releaseDate != null ? a.releaseDate : "";
            String db = b.releaseDate != null ? b.releaseDate : "";
            return db.compareTo(da);
        });
        return result;
    }

    public static List<Models.VideoItem> fetchAll(
            WatchlistStore.WatchlistState wl,
            Models.PushConfig cfg,
            ProgressCallback progressCb,
            List<String> errorsOut
    ) {
        final List<Models.ActressInfo> list = wl.actresses;
        final int total = list.size();
        if (total == 0) return new ArrayList<>();

        final List<Models.VideoItem> collected = Collections.synchronizedList(new ArrayList<>());
        final AtomicInteger done = new AtomicInteger(0);
        final CountDownLatch latch = new CountDownLatch(total);
        ExecutorService pool = Executors.newFixedThreadPool(4);

        for (final Models.ActressInfo actress : list) {
            pool.execute(() -> {
                try {
                    List<Models.VideoItem> items = fetchForActress(actress, wl.seenCodes, cfg, errorsOut);
                    collected.addAll(items);
                } finally {
                    int d = done.incrementAndGet();
                    if (progressCb != null) progressCb.onProgress(d, total, actress.name);
                    latch.countDown();
                }
            });
        }

        try {
            latch.await(90, TimeUnit.SECONDS);
        } catch (InterruptedException ignored) {
        } finally {
            pool.shutdownNow();
        }

        List<Models.VideoItem> sortedInput = new ArrayList<>(collected);
        Collections.sort(sortedInput, Comparator.comparingInt(a -> a.actressRank));

        Map<String, Models.VideoItem> merged = new LinkedHashMap<>();
        for (Models.VideoItem it : sortedInput) {
            String key = it.code.toUpperCase(Locale.US);
            if (merged.containsKey(key)) {
                Models.VideoItem ex = merged.get(key);
                if (!ex.actressName.contains(it.actressName)) {
                    ex.actressName += " / " + it.actressName;
                }
                if ("-".equals(ex.releaseDate) && !"-".equals(it.releaseDate)) {
                    ex.releaseDate = it.releaseDate;
                }
            } else {
                merged.put(key, it);
            }
        }

        List<Models.VideoItem> result = new ArrayList<>(merged.values());
        Collections.sort(result, (a, b) -> {
            if (a.isNew != b.isNew) return a.isNew ? -1 : 1;
            if (a.actressRank != b.actressRank) return Integer.compare(a.actressRank, b.actressRank);
            String da = a.releaseDate != null ? a.releaseDate : "";
            String db = b.releaseDate != null ? b.releaseDate : "";
            return db.compareTo(da);
        });
        return result;
    }
}
