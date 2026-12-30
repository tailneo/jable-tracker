package com.aiforone.jabletracker;

import android.content.Context;
import android.text.Html;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Calendar;
import java.util.Collections;
import java.util.Comparator;
import java.util.Date;
import java.util.HashMap;
import java.util.HashSet;
import java.util.Iterator;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;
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

    private static class DmmDetailRecord {
        String introJp = "";
        String studio = "";
        String duration = "";
        String coverUrl = "";
        long fetchedAtMs;
    }

    private static final String DETAIL_CACHE_FILE = "dmm_detail_cache.json";
    private static final int MAX_DETAIL_CACHE = 800;

    private static final OkHttpClient HTTP = new OkHttpClient.Builder()
            .dns(IPv4FirstDns.INSTANCE)
            .connectTimeout(12, TimeUnit.SECONDS)
            .readTimeout(14, TimeUnit.SECONDS)
            .followRedirects(true)
            .build();

    // Dedicated pool for parallel per-actress sub-sources (DMM DVD + DMM Digital + AV-Wiki)
    private static final ExecutorService SOURCE_POOL = Executors.newFixedThreadPool(12, r -> {
        Thread t = new Thread(r, "SourceFetcher");
        t.setDaemon(true);
        return t;
    });

    private static final ConcurrentHashMap<String, DmmDetailRecord> DETAIL_CACHE = new ConcurrentHashMap<>();
    private static final AtomicBoolean DETAIL_CACHE_LOADED = new AtomicBoolean(false);
    private static final Object DETAIL_LOCK = new Object();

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

    // Alphanumeric studio prefixes (e.g. 259LUXU, 300MIUM, 200GANA, T28, S2MBD, etc.)
    private static final Pattern RX_CID_SHIROUTO = Pattern.compile(
            "^(?:[a-z]_\\d+)?(200gana|230ore[a-z]{0,4}|259luxu|261ara|277dcv|300maan|300mium|300ntk|326eva|336knb|345simm|390jac|420hoi|435mfc|546erofv)0*(\\d{3,5})(?:4k|8k|uhd|bd|[a-z]{1,2})?$",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_CID_ALNUM = Pattern.compile(
            "^(?:[a-z]_\\d+|(?:4k|8k|uhd|bd)[_-]?|tk|k\\d+|\\d+)?(t28|s2mbd|s2m|r18|mkd|n1)0*(\\d{3,4})(?:4k|8k|uhd|bd|[a-z]{1,2})?$",
            Pattern.CASE_INSENSITIVE
    );
    // Standard DMM CID normalizer handling 4k/8k/uhd/bd prefixes & suffixes cleanly
    private static final Pattern RX_CID_NORM = Pattern.compile(
            "^(?:[a-z]_\\d+|(?:4k|8k|uhd)[_-]?|bd[_-]|tk|k\\d+|\\d+)?([a-z]{2,6})0*(\\d{3,4})(?:4k|8k|uhd|bd|[a-z]{1,2})?$",
            Pattern.CASE_INSENSITIVE
    );
    private static final Pattern RX_CID_BD_PREFIX = Pattern.compile(
            "^bd([a-z]{3,6})0*(\\d{3,4})(?:4k|8k|uhd|bd|[a-z]{1,2})?$",
            Pattern.CASE_INSENSITIVE
    );
    private static final Set<String> REAL_BD_STUDIOS = new HashSet<>(Arrays.asList("BDSR", "BDST", "BDSM", "BDM", "BDB"));

    private static final Pattern RX_VALID_CODE = Pattern.compile("^(?=[A-Z0-9]*[A-Z])[A-Z0-9]{2,9}-\\d{3,5}$");
    private static final Pattern RX_COMPILATION = Pattern.compile("(ベスト|\\bBEST\\b|総集編|オムニバス|詰め合わせ|コンプリート|\\d{1,2}時間|\\d+名|複数)", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_ROOKIE_CUE = Pattern.compile("(新人|デビュー|DEBUT|初撮り|初登場|専属)", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_SUBLINK_ANCHOR = Pattern.compile("<a\\b[^>]*>([^<]+)</a>", Pattern.CASE_INSENSITIVE);

    // DMM detail page patterns
    private static final Pattern RX_DMM_INTRO_DIV = Pattern.compile("<div\\b[^>]*class=\"[^\"]*mg-b20\\s+lh4[^\"]*\"[^>]*>([\\s\\S]*?)</div>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_DMM_INTRO_P = Pattern.compile("<p\\b[^>]*class=\"[^\"]*mg-b20[^\"]*\"[^>]*>([\\s\\S]*?)</p>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_META_DESC = Pattern.compile("<meta\\b[^>]*name=\"description\"[^>]*content=\"([^\"]+)\"", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_DMM_STUDIO = Pattern.compile("メーカー[：:]\\s*</td>\\s*<td[^>]*>([\\s\\S]*?)</td>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_DMM_DURATION = Pattern.compile("収録時間[：:]\\s*</td>\\s*<td[^>]*>([\\s\\S]*?)</td>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_DMM_OG_IMG = Pattern.compile("<meta\\b[^>]*property=\"og:image\"[^>]*content=\"([^\"]+)\"", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_BR = Pattern.compile("<br\\s*/?>", Pattern.CASE_INSENSITIVE);

    // Expanded actress alias equivalence groups
    private static final String[][] ALIAS_GROUPS = new String[][]{
            {"河北彩伽", "河北彩花"},
            {"凪ひかる", "凪光", "汐世", "有栖花あか", "有栖花绯", "有栖花緋"},
            {"楓カレン", "枫可怜", "楓可憐", "田中レモン", "田中柠檬", "田中檸檬"},
            {"本郷愛", "本乡爱", "本鄉愛", "二階堂夢", "二阶堂梦"},
            {"美谷朱音", "美谷朱里"},
            {"一宮留衣", "一宫留衣", "一宮るい", "一宫琉衣", "一宮琉衣"},
            {"新ありな", "新有菜", "橋本ありな", "桥本有菜", "橋本有菜"},
            {"山岸あや花", "山岸绮花", "山岸綺花", "山岸逢花"},
            {"鷲尾めい", "鹫尾芽衣", "筧ジュン", "笕纯"},
            {"小日向みゆう", "小日向美优", "小日向美優", "清原みゆう", "清原美优"},
            {"安齋らら", "安斋拉拉", "宇都宮しをん", "宇都宫紫苑", "RION"},
            {"miru", "坂道みる", "坂道美琉"},
            {"葵いぶき", "葵伊吹", "翼あおい", "翼葵"},
            {"児玉七海", "儿玉七海", "小倉七海", "小仓七海"},
            {"花アリス", "花爱丽丝", "乙白さやか", "乙白沙也加"},
            {"絵麗奈", "绘丽奈", "素海霖"},
            {"明里つむぎ", "明里䌷", "明里紬"},
            {"瀬戸環奈", "濑户环奈", "瀨戶環奈"},
            {"桜空もも", "樱空桃", "櫻空桃"},
            {"竹内有紀", "竹内有纪", "竹內有紀"},
            {"小沢菜穂", "小泽菜穗", "小澤菜穗"},
            {"深田えいみ", "深田咏美", "深田詠美", "天海こころ"},
            {"桜もこ", "樱萌子", "櫻萌子"}
    };

    // Verified Japanese stage-name renames used for parallel fallback queries on DMM & AV-Wiki
    private static final String[][] JP_RENAME_QUERY_GROUPS = new String[][]{
            {"河北彩花", "河北彩伽"},
            {"新ありな", "橋本ありな"},
            {"凪ひかる", "汐世", "有栖花あか"},
            {"楓カレン", "田中レモン"},
            {"本郷愛", "二階堂夢"},
            {"美谷朱音", "美谷朱里"},
            {"一宮るい", "一宮留衣"},
            {"山岸あや花", "山岸逢花"},
            {"鷲尾めい", "筧ジュン"},
            {"小日向みゆう", "清原みゆう"},
            {"安齋らら", "宇都宮しをん"},
            {"miru", "坂道みる"},
            {"葵いぶき", "翼あおい"},
            {"児玉七海", "小倉七海"},
            {"花アリス", "乙白さやか"}
    };

    private static String getPrimaryJpRenameAlias(String queryName, boolean[] aliasIsNewerOut) {
        if (aliasIsNewerOut != null && aliasIsNewerOut.length > 0) aliasIsNewerOut[0] = false;
        if (queryName == null) return null;
        String q = queryName.trim();
        if (q.isEmpty()) return null;
        for (String[] grp : JP_RENAME_QUERY_GROUPS) {
            for (int j = 0; j < grp.length; j++) {
                if (grp[j].equalsIgnoreCase(q)) {
                    if (aliasIsNewerOut != null && aliasIsNewerOut.length > 0) {
                        aliasIsNewerOut[0] = (j != 0);
                    }
                    return j == 0 ? grp[1] : grp[0];
                }
            }
        }
        return null;
    }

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

    static String normalizeCid(String cid) {
        if (cid == null || cid.isEmpty()) return null;
        String clean = cid.trim().toLowerCase(Locale.US);

        // 1. Known 3-digit Shirouto studio prefixes (e.g. 259luxu1780 -> 259LUXU-1780)
        Matcher sm = RX_CID_SHIROUTO.matcher(clean);
        if (sm.matches()) {
            return sm.group(1).toUpperCase(Locale.US) + "-" + sm.group(2);
        }

        // 2. Known alphanumeric studio prefixes (e.g. t2800640 -> T28-640)
        Matcher am = RX_CID_ALNUM.matcher(clean);
        if (am.matches()) {
            return am.group(1).toUpperCase(Locale.US) + "-" + am.group(2);
        }

        // 3. Blu-ray edition prefix "bd" when not a genuine studio code like BDSR
        Matcher bdm = RX_CID_BD_PREFIX.matcher(clean);
        if (bdm.matches()) {
            String wholePrefix = ("bd" + bdm.group(1)).toUpperCase(Locale.US);
            if (!REAL_BD_STUDIOS.contains(wholePrefix)) {
                String prefix = bdm.group(1).toUpperCase(Locale.US);
                if (!"CL".equals(prefix) && !"BK".equals(prefix) && !"BOD".equals(prefix)) {
                    return prefix + "-" + bdm.group(2);
                }
            }
        }

        // 4. Standard DMM CID (handles 4k/8k/uhd/bd_/h_xxx/tk/k9/numeric distributor prefixes)
        Matcher m = RX_CID_NORM.matcher(clean);
        if (!m.matches()) return null;
        String prefix = m.group(1).toUpperCase(Locale.US);
        String num = m.group(2);
        if ("CL".equals(prefix) || "BK".equals(prefix) || "BOD".equals(prefix)) return null;
        return prefix + "-" + num;
    }

    static boolean actressMatches(String haystack, Models.ActressInfo a) {
        if (haystack == null || haystack.isEmpty() || a == null) return false;
        String lowerHay = haystack.toLowerCase(Locale.US);

        String jp = a.jpName != null ? a.jpName.trim() : "";
        String cn = a.name != null ? a.name.trim() : "";
        String baseCn = !cn.isEmpty() ? cn.split(" ")[0].trim() : "";

        if (!jp.isEmpty() && lowerHay.contains(jp.toLowerCase(Locale.US))) {
            return true;
        }
        if (baseCn.length() >= 2 && lowerHay.contains(baseCn.toLowerCase(Locale.US))) {
            return true;
        }

        // Check expanded alias equivalence groups
        for (String[] group : ALIAS_GROUPS) {
            boolean targetInGroup = false;
            for (String alias : group) {
                if ((!jp.isEmpty() && alias.equalsIgnoreCase(jp))
                        || (!baseCn.isEmpty() && alias.equalsIgnoreCase(baseCn))
                        || (!cn.isEmpty() && alias.equalsIgnoreCase(cn))) {
                    targetInGroup = true;
                    break;
                }
            }
            if (targetInGroup) {
                for (String alias : group) {
                    if (lowerHay.contains(alias.toLowerCase(Locale.US))) {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    public static List<Models.VideoItem> fetchForActress(
            Models.ActressInfo actress,
            Set<String> seenSet,
            Set<String> favoriteSet,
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

        boolean[] aliasIsNewerHolder = new boolean[]{false};
        String aliasName = getPrimaryJpRenameAlias(queryName, aliasIsNewerHolder);
        boolean aliasIsNewer = aliasIsNewerHolder[0];
        String encodedAlias = null;
        if (aliasName != null && !aliasName.isEmpty()) {
            try {
                encodedAlias = URLEncoder.encode(aliasName, StandardCharsets.UTF_8.name());
            } catch (Exception e) {
                encodedAlias = aliasName;
            }
        }

        // Use limit=120 on DMM DVD so heavy OFJE/MIZD compilations & BD/bonus duplicates don't crowd out solo releases
        final String dvdUrl = "https://www.dmm.co.jp/mono/dvd/-/search/=/searchstr=" + encoded + "/limit=120/sort=date/";
        final String digitalUrl = "https://www.dmm.co.jp/digital/videoa/-/search/=/searchstr=" + encoded + "/sort=date/";
        final String avwUrl = "https://av-wiki.net/?s=" + encoded;
        final String aliasDvdUrl = encodedAlias != null ? ("https://www.dmm.co.jp/mono/dvd/-/search/=/searchstr=" + encodedAlias + "/limit=120/sort=date/") : null;
        final String aliasAvwUrl = encodedAlias != null ? ("https://av-wiki.net/?s=" + encodedAlias) : null;

        // Run DMM DVD + DMM Digital (digital/videoa) + AV-Wiki (+ rename alias fallbacks) concurrently!
        Future<String> fDvd = SOURCE_POOL.submit(() -> {
            try {
                return httpGet(dvdUrl, "age_check_done=1");
            } catch (Exception ex) {
                addError(errorsOut, actress.name + " DMM DVD: " + ex.getMessage());
                return null;
            }
        });
        Future<String> fDigital = SOURCE_POOL.submit(() -> {
            try {
                return httpGet(digitalUrl, "age_check_done=1");
            } catch (Exception ex) {
                addError(errorsOut, actress.name + " DMM Digital: " + ex.getMessage());
                return null;
            }
        });
        Future<String> fAvw = SOURCE_POOL.submit(() -> {
            try {
                return httpGet(avwUrl, "");
            } catch (Exception ex) {
                addError(errorsOut, actress.name + " AVWiki: " + ex.getMessage());
                return null;
            }
        });
        Future<String> fAliasDvd = aliasDvdUrl != null ? SOURCE_POOL.submit(() -> {
            try {
                return httpGet(aliasDvdUrl, "age_check_done=1");
            } catch (Exception ignored) {
                return null;
            }
        }) : null;
        Future<String> fAliasAvw = aliasAvwUrl != null ? SOURCE_POOL.submit(() -> {
            try {
                return httpGet(aliasAvwUrl, "");
            } catch (Exception ignored) {
                return null;
            }
        }) : null;

        String dvdHtml = getFutureSafe(fDvd, 15, errorsOut, actress.name + " DMM DVD 超时");
        String digitalHtml = getFutureSafe(fDigital, 15, errorsOut, actress.name + " DMM Digital 超时");
        String avwHtml = getFutureSafe(fAvw, 12, errorsOut, actress.name + " AVWiki 超时");
        String aliasDvdHtml = fAliasDvd != null ? getFutureSafe(fAliasDvd, 12, null, null) : null;
        String aliasAvwHtml = fAliasAvw != null ? getFutureSafe(fAliasAvw, 12, null, null) : null;

        // Parse Source 1: DMM Official DVD Catalog (parse current/latest stage name first)
        if (aliasIsNewer && aliasDvdHtml != null && !aliasDvdHtml.isEmpty()) {
            parseDmmSearchHtml(aliasDvdHtml, actress, queryName, seenSet, favoriteSet, cfg,
                    "DMM", "https://www.dmm.co.jp/mono/dvd/-/detail/=/cid=", byCode);
            if (dvdHtml != null && !dvdHtml.isEmpty()) {
                parseDmmSearchHtml(dvdHtml, actress, queryName, seenSet, favoriteSet, cfg,
                        "DMM", "https://www.dmm.co.jp/mono/dvd/-/detail/=/cid=", byCode);
            }
        } else {
            if (dvdHtml != null && !dvdHtml.isEmpty()) {
                parseDmmSearchHtml(dvdHtml, actress, queryName, seenSet, favoriteSet, cfg,
                        "DMM", "https://www.dmm.co.jp/mono/dvd/-/detail/=/cid=", byCode);
            }
            if (aliasDvdHtml != null && !aliasDvdHtml.isEmpty()) {
                parseDmmSearchHtml(aliasDvdHtml, actress, queryName, seenSet, favoriteSet, cfg,
                        "DMM", "https://www.dmm.co.jp/mono/dvd/-/detail/=/cid=", byCode);
            }
        }

        // Parse Source 2: DMM Official Digital Catalog (digital/videoa)
        if (digitalHtml != null && !digitalHtml.isEmpty()) {
            parseDmmSearchHtml(digitalHtml, actress, queryName, seenSet, favoriteSet, cfg,
                    "DMM配信", "https://www.dmm.co.jp/digital/videoa/-/detail/=/cid=", byCode);
        }

        // Parse Source 3: AV-Wiki (parse current/latest stage name first so newer works aren't truncated)
        if (aliasIsNewer && aliasAvwHtml != null && !aliasAvwHtml.isEmpty()) {
            parseAvWikiSearchHtml(aliasAvwHtml, aliasAvwUrl, actress, queryName, seenSet, favoriteSet, cfg, byCode);
            parseAvWikiSearchHtml(avwHtml, avwUrl, actress, queryName, seenSet, favoriteSet, cfg, byCode);
        } else {
            parseAvWikiSearchHtml(avwHtml, avwUrl, actress, queryName, seenSet, favoriteSet, cfg, byCode);
            if (aliasAvwHtml != null && !aliasAvwHtml.isEmpty()) {
                parseAvWikiSearchHtml(aliasAvwHtml, aliasAvwUrl, actress, queryName, seenSet, favoriteSet, cfg, byCode);
            }
        }

        List<Models.VideoItem> candidates = new ArrayList<>(byCode.values());
        Map<Models.VideoItem, Integer> idxMap = new HashMap<>();
        for (int i = 0; i < candidates.size(); i++) {
            idxMap.put(candidates.get(i), i);
        }
        Collections.sort(candidates, (a, b) -> {
            int ta = getCatalogPriorityTier(a);
            int tb = getCatalogPriorityTier(b);
            if (ta != tb) return Integer.compare(ta, tb);
            int da = (a.source != null && a.source.toUpperCase(Locale.US).contains("DMM")) ? 0 : 1;
            int db = (b.source != null && b.source.toUpperCase(Locale.US).contains("DMM")) ? 0 : 1;
            if (da != db) return Integer.compare(da, db);
            int ua = getUpcomingPriorityKey(a.releaseDate, a.statusTag);
            int ub = getUpcomingPriorityKey(b.releaseDate, b.statusTag);
            if (ua != ub) return Integer.compare(ub, ua);
            Integer ia = idxMap.get(a);
            Integer ib = idxMap.get(b);
            return Integer.compare(ia != null ? ia : 0, ib != null ? ib : 0);
        });
        List<Models.VideoItem> res = new ArrayList<>();
        int count = 0;
        for (Models.VideoItem it : candidates) {
            res.add(it);
            if (++count >= cfg.maxPerActress) break;
        }
        return res;
    }

    private static final Pattern RX_ACTRESS_COMPILATION = Pattern.compile(
            "(総集編|オムニバス|詰め合わせ|オールスター|プレコレ|廉価版|復刻版?|特選アウトレット|アウトレット|作品集|厳選セレクト|ロイヤルベスト|ザ・ベスト|THE\\s+BEST|(?<![A-Za-z])BEST\\s*(?:\\d|版|SELECTION|COLLECTION|OF|(?![-\\sA-Za-z]*(?:MATCH|FRIEND|PARTNER|BODY|SHOT|COUPLE)))|ベスト(?:ヒッツ|テクニック|\\d|版|選|セレクション|コレクション|アルバム|盤|\\s*$|\\s*[！!】\\)])|コンプリート(?:BEST|ベスト|BOX|ボックス|版|総集編|コレクション|\\d+時間|\\d+作品)|\\d{1,2}時間\\d{1,2}分|\\d{1,2}時間\\s*(?:スペシャル|SP|BEST|ベスト|総集編|BOX|コンプリート|コレクション|収録|vol|\\d枚組|超|\\s*$|\\s*[！!】\\)])|(?:240|300|360|480|600|720)分|\\d{2,}タイトル|合計\\d{2,}回|\\d{2,}名|複数|\\d{2,}人|[3-9]\\d本番|\\d{3,}本番|150発)",
            Pattern.CASE_INSENSITIVE
    );

    private static final Pattern RX_VR_CODE = Pattern.compile("^[A-Z0-9]*VR[A-Z0-9]*-\\d+$");

    private static final String[] COMPILATION_CODE_PREFIXES = {
            "OFJE-", "MIZD-", "PPBD-", "KIBD-", "IDBD-", "ONED-", "PBD-", "BBTU-",
            "JUSD-", "DAZD-", "CJOB-", "KWBD-", "FCDSS-", "RVG-",
            "IPOK-", "BMW-", "HMIX-", "RROY-", "ATKD-", "KRBV-"
    };

    private static final String[] GRAVURE_IMAGE_CODE_PREFIXES = {
            "OAE-", "FWAY-", "REBD-", "REBDB-", "MARR-", "MARN-",
            "MBR-", "MMR-", "LCDV-", "ENFD-", "TSDS-", "BMD-", "MMRAA-", "SBVD-"
    };

    // 0 = Regular AV, 1 = VR / Gravure Image Video (rarely on Jable), 2 = Compilation / Best / Reprint
    private static int getCatalogPriorityTier(Models.VideoItem it) {
        if (it == null) return 2;
        String code = it.getSafeCode();
        String t = it.title != null ? it.title : "";
        String tUp = t.toUpperCase(Locale.US);

        for (String p : COMPILATION_CODE_PREFIXES) {
            if (code.startsWith(p)) return 2;
        }
        if (RX_ACTRESS_COMPILATION.matcher(t).find()) return 2;

        if (RX_VR_CODE.matcher(code).matches()
                || tUp.contains("【VR】")
                || tUp.contains("8KVR")
                || tUp.contains("HQVR")
                || tUp.contains("ハイクオリティVR")) {
            return 1;
        }
        for (String p : GRAVURE_IMAGE_CODE_PREFIXES) {
            if (code.startsWith(p)) return 1;
        }
        if (t.contains("イメージビデオ") || tUp.contains("グラビアDVD")) {
            return 1;
        }
        return 0;
    }

    private static int getUpcomingPriorityKey(String releaseDate, String statusTag) {
        if ("最新发售".equals(releaseDate)) return 99999999;
        if (releaseDate == null || !releaseDate.matches("^\\d{4}/\\d{2}/\\d{2}$")) return 0;
        try {
            SimpleDateFormat sdf = new SimpleDateFormat("yyyy/MM/dd", Locale.US);
            sdf.setLenient(false);
            Date dt = sdf.parse(releaseDate);
            if (dt != null) {
                long todayStart = System.currentTimeMillis() - 24L * 60 * 60 * 1000L;
                if (dt.getTime() >= todayStart || "预约".equals(statusTag)) {
                    String digits = releaseDate.replace("/", "");
                    return Integer.parseInt(digits);
                }
            }
        } catch (Exception ignored) {
        }
        return 0;
    }

    private static void parseAvWikiSearchHtml(
            String avwHtml,
            String avwUrl,
            Models.ActressInfo actress,
            String queryName,
            Set<String> seenSet,
            Set<String> favoriteSet,
            Models.PushConfig cfg,
            Map<String, Models.VideoItem> byCode
    ) {
        if (avwHtml == null || avwHtml.isEmpty()) return;
        int targetRegular = Math.max(6, cfg.maxPerActress);
        int regularAdded = 0;
        int totalAdded = 0;
        Matcher artM = RX_AVW_ARTICLE.matcher(avwHtml);
        while (artM.find() && regularAdded < targetRegular && totalAdded < 20) {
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
                Models.VideoItem ex = byCode.get(code);
                if (ex.source != null && !ex.source.contains("AVWiki")) {
                    ex.source += "+AVWiki";
                }
                continue;
            }

            String cover = "";
            Matcher dsM = RX_AVW_DATA_SRC.matcher(art);
            if (dsM.find()) cover = CoverLoader.normalizeCoverUrl(dsM.group(1));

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
            item.statusTag = "收录";
            item.releaseDate = "-";
            item.source = "AVWiki";
            item.detailUrl = detail;
            item.coverUrl = cover;
            item.isNew = seenSet == null || !seenSet.contains(code);
            item.isFavorite = favoriteSet != null && favoriteSet.contains(code);
            byCode.put(code, item);
            totalAdded++;
            if (getCatalogPriorityTier(item) == 0) regularAdded++;
        }
    }

    private static void parseDmmSearchHtml(
            String html,
            Models.ActressInfo actress,
            String queryName,
            Set<String> seenSet,
            Set<String> favoriteSet,
            Models.PushConfig cfg,
            String sourceLabel,
            String detailPrefix,
            Map<String, Models.VideoItem> byCode
    ) {
        int regularAdded = 0;
        int totalAdded = 0;
        int targetRegular = Math.max(8, cfg.maxPerActress * 2);
        Matcher liM = RX_LI.matcher(html);
        while (liM.find() && regularAdded < targetRegular && totalAdded < 64) {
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

            // Skip DMM catalog items with explicit release date older than 1 year (365 days)
            if (!relDate.isEmpty()) {
                try {
                    SimpleDateFormat sdf = new SimpleDateFormat("yyyy/MM/dd", Locale.US);
                    sdf.setLenient(false);
                    Date d = sdf.parse(relDate);
                    if (d != null && (System.currentTimeMillis() - d.getTime()) > 365L * 24 * 60 * 60 * 1000L) {
                        continue;
                    }
                } catch (Exception ignored) {
                }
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
                Models.VideoItem ex = byCode.get(code);
                if (!isLimitedDup) {
                    if (ex.title == null || ex.title.isEmpty()) ex.title = title;
                    if (("-".equals(ex.releaseDate) || ex.releaseDate == null || ex.releaseDate.isEmpty()) && !relDate.isEmpty()) {
                        ex.releaseDate = relDate;
                    }
                    if ((ex.coverUrl == null || ex.coverUrl.isEmpty()) && !cover.isEmpty()) {
                        ex.coverUrl = cover;
                    }
                    if ("DMM".equals(sourceLabel)) {
                        ex.detailUrl = detailPrefix + rawCid + "/";
                    }
                }
                if (ex.source != null && !ex.source.contains(sourceLabel)) {
                    ex.source += "+" + sourceLabel;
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
            item.source = sourceLabel;
            item.detailUrl = detailPrefix + rawCid + "/";
            item.coverUrl = cover;
            item.isNew = seenSet == null || !seenSet.contains(code);
            item.isFavorite = favoriteSet != null && favoriteSet.contains(code);
            byCode.put(code, item);
            totalAdded++;
            if (getCatalogPriorityTier(item) == 0) regularAdded++;
        }
    }

    private static String getFutureSafe(Future<String> f, int timeoutSec, List<String> errorsOut, String timeoutMsg) {
        try {
            return f.get(timeoutSec, TimeUnit.SECONDS);
        } catch (Exception e) {
            f.cancel(true);
            addError(errorsOut, timeoutMsg);
            return null;
        }
    }

    private static void addError(List<String> errorsOut, String msg) {
        if (errorsOut == null || msg == null || msg.isEmpty()) return;
        synchronized (errorsOut) {
            errorsOut.add(msg);
        }
    }

    private static String extractDmmSummary(String sublink, Models.ActressInfo actress) {
        if (sublink == null || sublink.trim().isEmpty()) return "";
        String s = sublink.trim();
        if (actress != null && actress.jpName != null && !actress.jpName.isEmpty()) {
            if (s.equalsIgnoreCase(actress.jpName.trim())) return "";
        }
        return s.length() >= 4 ? s : "";
    }

    /**
     * Fetches full DMM synopsis, studio, and duration on demand (cached in memory & disk)
     * for the Video Detail Bottom Sheet.
     */
    public static boolean fetchDmmDetail(Context ctx, Models.VideoItem item, boolean autoTranslate) {
        if (item == null) return false;
        ensureDetailCacheLoaded(ctx);
        String codeKey = item.getSafeCode();

        DmmDetailRecord cached = !codeKey.isEmpty() ? DETAIL_CACHE.get(codeKey) : null;
        if (cached != null) {
            applyDetailRecord(ctx, item, cached, autoTranslate);
            return true;
        }

        String url = item.detailUrl != null ? item.detailUrl.trim() : "";
        boolean isDmmDetail = url.toLowerCase(Locale.US).contains("dmm.co.jp/")
                && url.toLowerCase(Locale.US).contains("/detail/");
        if (!isDmmDetail) {
            item.detailLoaded = true;
            return false;
        }

        try {
            String html = httpGet(url, "age_check_done=1");
            if (html == null || html.isEmpty()) {
                return false;
            }
            DmmDetailRecord rec = new DmmDetailRecord();
            rec.fetchedAtMs = System.currentTimeMillis();

            Matcher sm = RX_DMM_STUDIO.matcher(html);
            if (sm.find()) rec.studio = cleanText(sm.group(1));

            Matcher dm = RX_DMM_DURATION.matcher(html);
            if (dm.find()) rec.duration = cleanText(dm.group(1));

            Matcher ogM = RX_DMM_OG_IMG.matcher(html);
            if (ogM.find()) rec.coverUrl = ogM.group(1).trim();

            String raw = "";
            Matcher divM = RX_DMM_INTRO_DIV.matcher(html);
            if (divM.find()) {
                String inner = divM.group(1);
                Matcher pm = RX_DMM_INTRO_P.matcher(inner);
                raw = pm.find() ? pm.group(1) : inner;
            }
            if (raw.trim().isEmpty()) {
                Matcher mm = RX_META_DESC.matcher(html);
                if (mm.find()) raw = mm.group(1);
            }
            if (!raw.trim().isEmpty()) {
                raw = raw.replaceAll("(?is)<p\\b[^>]*class=\"[^\"]*caution[^\"]*\"[^>]*>[\\s\\S]*?</p>", "");
                raw = RX_BR.matcher(raw).replaceAll("\n");
                raw = RX_HTML_TAG.matcher(raw).replaceAll(" ");
                raw = Html.fromHtml(raw, Html.FROM_HTML_MODE_LEGACY).toString();
                raw = raw.replaceAll("[ \\t]+", " ");
                raw = raw.replaceAll("\\n\\s*\\n+", "\n").trim();
                raw = raw.replaceFirst("(?i)^【FANZA\\(ファンザ\\)】[^\\n。]*?DVD詳細ページ[。\\s]*", "").trim();
                raw = raw.replaceAll("※\\s*配信方法によって収録内容が異なる場合があります[。\\s]*", "").trim();
                if (raw.length() > 900) raw = raw.substring(0, 900) + "...";
                rec.introJp = raw;
            }

            if (!codeKey.isEmpty() && (!rec.introJp.isEmpty() || !rec.studio.isEmpty() || !rec.duration.isEmpty())) {
                DETAIL_CACHE.put(codeKey, rec);
                persistDetailCache(ctx);
            }
            applyDetailRecord(ctx, item, rec, autoTranslate);
            return true;
        } catch (Exception ignored) {
            return false;
        }
    }

    private static void applyDetailRecord(
            Context ctx,
            Models.VideoItem item,
            DmmDetailRecord rec,
            boolean autoTranslate
    ) {
        if (rec.studio != null && !rec.studio.isEmpty()) item.studio = rec.studio;
        if (rec.duration != null && !rec.duration.isEmpty()) item.duration = rec.duration;
        if ((item.coverUrl == null || item.coverUrl.isEmpty()) && rec.coverUrl != null && !rec.coverUrl.isEmpty()) {
            item.coverUrl = rec.coverUrl;
        }
        if (rec.introJp != null && !rec.introJp.isEmpty()) {
            item.dmmIntroJp = rec.introJp;
            if (autoTranslate && (item.dmmIntroZh == null || item.dmmIntroZh.isEmpty())) {
                item.dmmIntroZh = TextLocalizer.localizeSingleText(ctx, rec.introJp);
            }
        }
        item.detailLoaded = true;
    }

    private static void ensureDetailCacheLoaded(Context ctx) {
        if (ctx == null || DETAIL_CACHE_LOADED.get()) return;
        synchronized (DETAIL_LOCK) {
            if (DETAIL_CACHE_LOADED.get()) return;
            try {
                File f = new File(ctx.getApplicationContext().getFilesDir(), DETAIL_CACHE_FILE);
                if (f.exists()) {
                    ByteArrayOutputStream baos = new ByteArrayOutputStream();
                    try (FileInputStream fis = new FileInputStream(f)) {
                        byte[] buf = new byte[4096];
                        int n;
                        while ((n = fis.read(buf)) != -1) baos.write(buf, 0, n);
                    }
                    JSONObject root = new JSONObject(new String(baos.toByteArray(), StandardCharsets.UTF_8));
                    Iterator<String> keys = root.keys();
                    while (keys.hasNext()) {
                        String k = keys.next();
                        JSONObject o = root.optJSONObject(k);
                        if (o == null) continue;
                        DmmDetailRecord r = new DmmDetailRecord();
                        r.introJp = o.optString("introJp", "");
                        r.studio = o.optString("studio", "");
                        r.duration = o.optString("duration", "");
                        r.coverUrl = o.optString("coverUrl", "");
                        r.fetchedAtMs = o.optLong("fetchedAtMs", 0L);
                        DETAIL_CACHE.put(k, r);
                    }
                }
            } catch (Exception ignored) {
            } finally {
                DETAIL_CACHE_LOADED.set(true);
            }
        }
    }

    private static void persistDetailCache(Context ctx) {
        if (ctx == null) return;
        synchronized (DETAIL_LOCK) {
            try {
                List<Map.Entry<String, DmmDetailRecord>> entries = new ArrayList<>(DETAIL_CACHE.entrySet());
                if (entries.size() > MAX_DETAIL_CACHE) {
                    entries.sort((a, b) -> Long.compare(b.getValue().fetchedAtMs, a.getValue().fetchedAtMs));
                    entries = entries.subList(0, MAX_DETAIL_CACHE);
                }
                JSONObject root = new JSONObject();
                for (Map.Entry<String, DmmDetailRecord> e : entries) {
                    DmmDetailRecord r = e.getValue();
                    JSONObject o = new JSONObject();
                    o.put("introJp", r.introJp != null ? r.introJp : "");
                    o.put("studio", r.studio != null ? r.studio : "");
                    o.put("duration", r.duration != null ? r.duration : "");
                    o.put("coverUrl", r.coverUrl != null ? r.coverUrl : "");
                    o.put("fetchedAtMs", r.fetchedAtMs);
                    root.put(e.getKey(), o);
                }
                File f = new File(ctx.getApplicationContext().getFilesDir(), DETAIL_CACHE_FILE);
                WatchlistStore.writeTextAtomic(f, root.toString());
            } catch (Exception ignored) {
            }
        }
    }

    public static List<Models.VideoItem> fetchAndEnrich(
            Context ctx,
            WatchlistStore.WatchlistState wl,
            Models.PushConfig cfg,
            StageProgressCallback stageCb,
            List<String> errorsOut
    ) {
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
                wl != null ? wl.favoriteCodes : Collections.emptySet(),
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

        // Stage 2: Verify Jable public search index (skip verifying already-seen videos for massive speedup!)
        JableIndexVerifier.verifyBatch(
                ctx,
                items,
                cfg,
                true,
                (done, total, code) -> {
                    if (stageCb != null) stageCb.onStageProgress("verify", done, total, code);
                }
        );

        // Stage 3: Auto-localize titles & summaries to Simplified Chinese (8-title batching)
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

        // Default sort: Jable verified first -> new first -> actress rank -> release date desc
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
                    minCal.add(Calendar.DAY_OF_MONTH, -185);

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
            Set<String> favoriteSet,
            Models.PushConfig cfg,
            ProgressCallback progressCb,
            List<String> errorsOut
    ) {
        final int maxRookies = 80;
        final boolean includeUpcoming = (cfg == null || cfg.includeUpcoming);

        String encodedRookie;
        try {
            encodedRookie = URLEncoder.encode("新人", StandardCharsets.UTF_8.name());
        } catch (Exception e) {
            encodedRookie = "%E6%96%B0%E4%BA%BA";
        }

        final List<Models.ActressInfo> featured = getFeaturedRookies();
        final String[][] dmmSources = new String[][]{
                {"FANZA出道人气榜 P1", "https://www.dmm.co.jp/mono/dvd/-/list/=/article=keyword/id=6002/sort=ranking/", "0"},
                {"FANZA出道人气榜 P2", "https://www.dmm.co.jp/mono/dvd/-/list/=/article=keyword/id=6002/sort=ranking/page=2/", "0"},
                {"FANZA出道发售榜 P1", "https://www.dmm.co.jp/mono/dvd/-/list/=/article=keyword/id=6002/sort=date/", "0"},
                {"FANZA出道发售榜 P2", "https://www.dmm.co.jp/mono/dvd/-/list/=/article=keyword/id=6002/sort=date/page=2/", "0"},
                {"FANZA出道发售榜 P3", "https://www.dmm.co.jp/mono/dvd/-/list/=/article=keyword/id=6002/sort=date/page=3/", "0"},
                {"DMM新人检索 P1", "https://www.dmm.co.jp/mono/dvd/-/search/=/searchstr=" + encodedRookie + "/sort=date/", "1"},
                {"DMM新人检索 P2", "https://www.dmm.co.jp/mono/dvd/-/search/=/searchstr=" + encodedRookie + "/sort=date/page=2/", "1"}
        };

        final int totalSteps = featured.size() + dmmSources.length + 1;
        final AtomicInteger doneSteps = new AtomicInteger(0);

        // Parallelize featured rookies + all 7 DMM/FANZA rookie pages on a 4-thread pool!
        @SuppressWarnings("unchecked")
        final List<Models.VideoItem>[] featuredResults = new List[featured.size()];
        final String[] dmmHtmlPages = new String[dmmSources.length];

        ExecutorService rookiePool = Executors.newFixedThreadPool(4);
        CountDownLatch latch = new CountDownLatch(featured.size() + dmmSources.length);

        Models.PushConfig featuredCfg = new Models.PushConfig();
        featuredCfg.includeUpcoming = includeUpcoming;
        featuredCfg.maxPerActress = 4;

        for (int i = 0; i < featured.size(); i++) {
            final int idx = i;
            final Models.ActressInfo actress = featured.get(i);
            rookiePool.execute(() -> {
                try {
                    featuredResults[idx] = fetchForActress(
                            actress,
                            seenSet != null ? seenSet : Collections.emptySet(),
                            favoriteSet != null ? favoriteSet : Collections.emptySet(),
                            featuredCfg,
                            errorsOut
                    );
                } catch (Exception ex) {
                    addError(errorsOut, "实力新人/" + actress.name + ": " + ex.getMessage());
                } finally {
                    int d = doneSteps.incrementAndGet();
                    if (progressCb != null) progressCb.onProgress(d, totalSteps, actress.name);
                    latch.countDown();
                }
            });
        }

        for (int i = 0; i < dmmSources.length; i++) {
            final int idx = i;
            final String srcName = dmmSources[i][0];
            final String srcUrl = dmmSources[i][1];
            rookiePool.execute(() -> {
                try {
                    dmmHtmlPages[idx] = httpGet(srcUrl, "age_check_done=1");
                } catch (Exception ex) {
                    addError(errorsOut, "实力新人/" + srcName + ": " + ex.getMessage());
                } finally {
                    int d = doneSteps.incrementAndGet();
                    if (progressCb != null) progressCb.onProgress(d, totalSteps, srcName);
                    latch.countDown();
                }
            });
        }

        try {
            if (!latch.await(60, TimeUnit.SECONDS)) {
                addError(errorsOut, "新人榜单部分页面抓取超时，已汇总已获取结果");
            }
        } catch (InterruptedException ignored) {
        } finally {
            rookiePool.shutdownNow();
        }

        // Merge results deterministically in priority order
        Map<String, Models.VideoItem> byCode = new LinkedHashMap<>();
        Map<String, Integer> actressCounts = new HashMap<>();
        int orderCounter = 0;

        for (int i = 0; i < featured.size(); i++) {
            List<Models.VideoItem> fItems = featuredResults[i];
            if (fItems == null) continue;
            int kept = 0;
            for (Models.VideoItem it : fItems) {
                if (kept >= 3 || byCode.size() >= maxRookies) break;
                String codeKey = it.getSafeCode();
                if (codeKey.isEmpty() || byCode.containsKey(codeKey)) continue;
                orderCounter++;
                it.actressRank = orderCounter;
                it.isRookie = true;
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
        }

        for (int i = 0; i < dmmSources.length; i++) {
            String html = dmmHtmlPages[i];
            if (html == null || html.isEmpty()) continue;
            boolean requireCue = "1".equals(dmmSources[i][2]);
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
                        if (!"潜力新人".equals(actressName) && "潜力新人".equals(ex.actressName)) {
                            ex.actressName = actressName;
                            ex.actressJpName = actressName;
                        }
                        ex.detailUrl = "https://www.dmm.co.jp/mono/dvd/-/detail/=/cid=" + rawCid + "/";
                    }
                    continue;
                }

                Integer prevCnt = actressCounts.get(actressName);
                if (!"潜力新人".equals(actressName) && prevCnt != null && prevCnt >= 3) {
                    continue;
                }

                orderCounter++;
                if (!"潜力新人".equals(actressName)) {
                    actressCounts.put(actressName, prevCnt == null ? 1 : prevCnt + 1);
                }

                Models.VideoItem item = new Models.VideoItem();
                item.actressRank = orderCounter;
                item.isRookie = true;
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
                item.isFavorite = favoriteSet != null && favoriteSet.contains(code);
                byCode.put(code, item);
            }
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
                    if (dsM.find()) cover = CoverLoader.normalizeCoverUrl(dsM.group(1));

                    String detail = avwUrl;
                    Matcher rmM = RX_AVW_READ_MORE.matcher(art);
                    if (rmM.find()) detail = rmM.group(1);

                    String excerpt = "";
                    Matcher exM = RX_AVW_EXCERPT.matcher(art);
                    if (exM.find()) {
                        excerpt = cleanText(exM.group(1));
                        if (excerpt.equals(title)) excerpt = "";
                    }

                    orderCounter++;
                    if (!"潜力新人".equals(actressName)) {
                        actressCounts.put(actressName, prevCnt == null ? 1 : prevCnt + 1);
                    }

                    Models.VideoItem item = new Models.VideoItem();
                    item.actressRank = orderCounter;
                    item.isRookie = true;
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
                    item.isFavorite = favoriteSet != null && favoriteSet.contains(code);
                    byCode.put(code, item);
                }
            } catch (Exception ex) {
                addError(errorsOut, "实力新人/AVWiki: " + ex.getMessage());
            }
        }
        int finalStep = doneSteps.incrementAndGet();
        if (progressCb != null) progressCb.onProgress(Math.min(totalSteps, finalStep), totalSteps, "实力新人汇总");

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
                    List<Models.VideoItem> items = fetchForActress(
                            actress, wl.seenCodes, wl.favoriteCodes, cfg, errorsOut);
                    collected.addAll(items);
                } finally {
                    int d = done.incrementAndGet();
                    if (progressCb != null) progressCb.onProgress(d, total, actress.name);
                    latch.countDown();
                }
            });
        }

        try {
            if (!latch.await(90, TimeUnit.SECONDS)) {
                addError(errorsOut, "部分女优抓取超时（已完成 " + done.get() + "/" + total + "），已保留已获取数据");
            }
        } catch (InterruptedException ignored) {
        } finally {
            pool.shutdownNow();
        }

        List<Models.VideoItem> sortedInput = new ArrayList<>(collected);
        Collections.sort(sortedInput, Comparator.comparingInt(a -> a.actressRank));

        Map<String, Models.VideoItem> merged = new LinkedHashMap<>();
        for (Models.VideoItem it : sortedInput) {
            String key = it.getSafeCode();
            if (key.isEmpty()) continue;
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
