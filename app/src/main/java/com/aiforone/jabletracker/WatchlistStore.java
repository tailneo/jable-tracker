package com.aiforone.jabletracker;

import android.content.Context;
import android.content.SharedPreferences;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Date;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.TimeZone;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public class WatchlistStore {

    private static final String WATCHLIST_FILE = "watchlist.json";
    private static final String PREFS_NAME = "jable_tracker_prefs";
    private static final Object CONFIG_LOCK = new Object();
    private static final ExecutorService SAVE_EXEC = Executors.newSingleThreadExecutor(r -> {
        Thread t = new Thread(r, "WatchlistWriter");
        t.setDaemon(true);
        return t;
    });

    public static class WatchlistState {
        public String generatedAt = "";
        public List<Models.ActressInfo> actresses = new ArrayList<>();
        public Set<String> seenCodes = new HashSet<>();
        public Set<String> favoriteCodes = new HashSet<>();

        public WatchlistState copy() {
            WatchlistState c = new WatchlistState();
            c.generatedAt = this.generatedAt;
            for (Models.ActressInfo a : this.actresses) {
                if (a != null) c.actresses.add(a.copy());
            }
            c.seenCodes.addAll(this.seenCodes);
            c.favoriteCodes.addAll(this.favoriteCodes);
            return c;
        }
    }

    public static class ImportResult {
        public boolean success;
        public String message = "";
        public int actressCount;
        public int seenCount;
        public int favoriteCount;
        public int addedActresses;
        public int addedSeen;
        public int addedFavorites;
    }

    private static String readStream(InputStream in) throws Exception {
        ByteArrayOutputStream baos = new ByteArrayOutputStream();
        byte[] buf = new byte[4096];
        int n;
        while ((n = in.read(buf)) != -1) baos.write(buf, 0, n);
        return new String(baos.toByteArray(), StandardCharsets.UTF_8);
    }

    public static synchronized WatchlistState load(Context ctx) {
        File file = new File(ctx.getFilesDir(), WATCHLIST_FILE);
        String json = null;
        try {
            if (!file.exists()) {
                try (InputStream in = ctx.getAssets().open("default_watchlist.json")) {
                    json = readStream(in);
                }
                writeTextAtomic(file, json);
            } else {
                try (FileInputStream fis = new FileInputStream(file)) {
                    json = readStream(fis);
                }
            }
        } catch (Exception e) {
            e.printStackTrace();
        }
        return parseJson(json);
    }

    public static synchronized List<Models.ActressInfo> loadDefaultActresses(Context ctx) {
        try (InputStream in = ctx.getAssets().open("default_watchlist.json")) {
            return parseJson(readStream(in)).actresses;
        } catch (Exception e) {
            return new ArrayList<>();
        }
    }

    private static WatchlistState parseJson(String json) {
        WatchlistState state = new WatchlistState();
        if (json == null || json.trim().isEmpty()) return state;
        try {
            JSONObject root = new JSONObject(json);
            state.generatedAt = root.optString("generatedAt", "");
            JSONArray arr = root.optJSONArray("top20");
            if (arr != null) {
                for (int i = 0; i < arr.length(); i++) {
                    JSONObject o = arr.optJSONObject(i);
                    if (o == null) continue;
                    String name = o.optString("name", "").trim();
                    String jpName = o.optString("jpName", "").trim();
                    if (name.isEmpty() && jpName.isEmpty()) continue;
                    if (name.isEmpty()) name = jpName;
                    if (jpName.isEmpty()) jpName = name;
                    state.actresses.add(new Models.ActressInfo(
                            state.actresses.size() + 1,
                            name,
                            jpName,
                            o.optString("modelUrl", "-")
                    ));
                }
            }
            JSONArray seen = root.optJSONArray("seenVideoCodes");
            if (seen != null) {
                for (int i = 0; i < seen.length(); i++) {
                    String c = seen.optString(i, "").trim().toUpperCase(Locale.US);
                    if (!c.isEmpty()) state.seenCodes.add(c);
                }
            }
            JSONArray favs = root.optJSONArray("favoriteCodes");
            if (favs != null) {
                for (int i = 0; i < favs.length(); i++) {
                    String c = favs.optString(i, "").trim().toUpperCase(Locale.US);
                    if (!c.isEmpty()) state.favoriteCodes.add(c);
                }
            }
        } catch (Exception e) {
            e.printStackTrace();
        }
        return state;
    }

    public static String exportWatchlistJson(WatchlistState state) throws Exception {
        JSONObject root = new JSONObject();
        SimpleDateFormat iso = new SimpleDateFormat("yyyy-MM-dd'T'HH:mm:ss'Z'", Locale.US);
        iso.setTimeZone(TimeZone.getTimeZone("UTC"));
        String ts = iso.format(new Date());
        state.generatedAt = ts;
        root.put("generatedAt", ts);

        JSONArray topArr = new JSONArray();
        for (int i = 0; i < state.actresses.size(); i++) {
            Models.ActressInfo a = state.actresses.get(i);
            if (a == null) continue;
            a.rank = topArr.length() + 1;
            JSONObject o = new JSONObject();
            o.put("rank", a.rank);
            o.put("name", a.name);
            o.put("jpName", a.jpName);
            o.put("modelUrl", a.modelUrl != null && !a.modelUrl.isEmpty() ? a.modelUrl : "-");
            topArr.put(o);
        }
        root.put("top20", topArr);

        List<String> sortedSeen = new ArrayList<>(state.seenCodes);
        Collections.sort(sortedSeen);
        JSONArray seenArr = new JSONArray();
        for (String c : sortedSeen) {
            if (c != null && !c.trim().isEmpty()) seenArr.put(c.trim().toUpperCase(Locale.US));
        }
        root.put("seenVideoCodes", seenArr);

        List<String> sortedFavs = new ArrayList<>(state.favoriteCodes);
        Collections.sort(sortedFavs);
        JSONArray favArr = new JSONArray();
        for (String c : sortedFavs) {
            if (c != null && !c.trim().isEmpty()) favArr.put(c.trim().toUpperCase(Locale.US));
        }
        root.put("favoriteCodes", favArr);

        return root.toString(2);
    }

    public static synchronized ImportResult importWatchlistJson(
            Context ctx,
            WatchlistState current,
            String json,
            boolean merge
    ) {
        ImportResult res = new ImportResult();
        if (json == null || json.trim().isEmpty()) {
            res.success = false;
            res.message = "导入内容为空";
            return res;
        }
        try {
            String trimmed = json.trim();
            if (trimmed.startsWith("\uFEFF")) trimmed = trimmed.substring(1).trim();
            JSONObject root = new JSONObject(trimmed);
            boolean hasTop = root.has("top20");
            boolean hasSeen = root.has("seenVideoCodes");
            boolean hasFav = root.has("favoriteCodes");
            if (!hasTop && !hasSeen && !hasFav) {
                res.success = false;
                res.message = "无效的 watchlist.json 格式（缺少 top20 / seenVideoCodes / favoriteCodes 字段）";
                return res;
            }

            WatchlistState incoming = parseJson(trimmed);
            if (!merge) {
                if (hasTop && !incoming.actresses.isEmpty()) {
                    current.actresses.clear();
                    current.actresses.addAll(incoming.actresses);
                    res.addedActresses = incoming.actresses.size();
                }
                if (hasSeen) {
                    current.seenCodes.clear();
                    current.seenCodes.addAll(incoming.seenCodes);
                    res.addedSeen = incoming.seenCodes.size();
                }
                current.favoriteCodes.clear();
                current.favoriteCodes.addAll(incoming.favoriteCodes);
                res.addedFavorites = incoming.favoriteCodes.size();
            } else {
                Set<String> existingKeys = new HashSet<>();
                for (Models.ActressInfo a : current.actresses) {
                    if (a.jpName != null && !a.jpName.trim().isEmpty()) {
                        existingKeys.add(a.jpName.trim().toLowerCase(Locale.US));
                    }
                    if (a.name != null && !a.name.trim().isEmpty()) {
                        existingKeys.add(a.name.trim().toLowerCase(Locale.US));
                    }
                }
                for (Models.ActressInfo a : incoming.actresses) {
                    String jpKey = a.jpName != null ? a.jpName.trim().toLowerCase(Locale.US) : "";
                    String nameKey = a.name != null ? a.name.trim().toLowerCase(Locale.US) : "";
                    boolean dup = (!jpKey.isEmpty() && existingKeys.contains(jpKey))
                            || (!nameKey.isEmpty() && existingKeys.contains(nameKey));
                    if (!dup) {
                        current.actresses.add(new Models.ActressInfo(
                                current.actresses.size() + 1, a.name, a.jpName, a.modelUrl));
                        if (!jpKey.isEmpty()) existingKeys.add(jpKey);
                        if (!nameKey.isEmpty()) existingKeys.add(nameKey);
                        res.addedActresses++;
                    }
                }
                for (String c : incoming.seenCodes) {
                    if (current.seenCodes.add(c)) res.addedSeen++;
                }
                for (String c : incoming.favoriteCodes) {
                    if (current.favoriteCodes.add(c)) res.addedFavorites++;
                }
            }

            for (int i = 0; i < current.actresses.size(); i++) {
                current.actresses.get(i).rank = i + 1;
            }
            if (ctx != null) {
                save(ctx, current);
            }

            res.success = true;
            res.actressCount = current.actresses.size();
            res.seenCount = current.seenCodes.size();
            res.favoriteCount = current.favoriteCodes.size();
            if (merge) {
                res.message = String.format(Locale.CHINA,
                        "合并导入成功：新增女优 %d 位、新增已看 %d 部、新增收藏 %d 部（当前共 %d 位女优 / %d 已看 / %d 收藏）",
                        res.addedActresses, res.addedSeen, res.addedFavorites,
                        res.actressCount, res.seenCount, res.favoriteCount);
            } else {
                res.message = String.format(Locale.CHINA,
                        "覆盖导入成功：当前共 %d 位女优、%d 部已看记录、%d 部收藏",
                        res.actressCount, res.seenCount, res.favoriteCount);
            }
            return res;
        } catch (Exception e) {
            res.success = false;
            res.message = "JSON 解析失败：" + e.getMessage();
            return res;
        }
    }

    public static synchronized void save(Context ctx, WatchlistState state) {
        if (ctx == null || state == null) return;
        try {
            String json = exportWatchlistJson(state);
            File file = new File(ctx.getFilesDir(), WATCHLIST_FILE);
            writeTextAtomic(file, json);
        } catch (Exception e) {
            e.printStackTrace();
        }
    }

    public static void saveAsync(Context ctx, WatchlistState state) {
        if (ctx == null || state == null) return;
        final Context appCtx = ctx.getApplicationContext();
        final WatchlistState snapshot = state.copy();
        SAVE_EXEC.execute(() -> save(appCtx, snapshot));
    }

    public static void writeTextAtomic(File target, String content) throws Exception {
        File parent = target.getParentFile();
        if (parent != null && !parent.exists()) {
            parent.mkdirs();
        }
        File tmp = new File(parent, target.getName() + ".tmp");
        byte[] bytes = content.getBytes(StandardCharsets.UTF_8);
        try (FileOutputStream fos = new FileOutputStream(tmp)) {
            fos.write(bytes);
            fos.flush();
            try {
                fos.getFD().sync();
            } catch (Exception ignored) {
            }
        }
        if (!tmp.renameTo(target)) {
            // Fallback: copy-overwrite and remove temp file
            try (FileOutputStream fos = new FileOutputStream(target)) {
                fos.write(bytes);
                fos.flush();
            } finally {
                if (tmp.exists()) tmp.delete();
            }
        }
    }

    public static Models.PushConfig loadConfig(Context ctx) {
        synchronized (CONFIG_LOCK) {
            Context appCtx = ctx.getApplicationContext() != null ? ctx.getApplicationContext() : ctx;
            SharedPreferences sp = appCtx.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE);
            Models.PushConfig cfg = new Models.PushConfig();
            cfg.channel = sp.getString("channel", "none");
            cfg.tokenOrUrl = sp.getString("tokenOrUrl", "");
            cfg.includeUpcoming = sp.getBoolean("includeUpcoming", true);
            cfg.onlyJableIndexed = sp.getBoolean("onlyJableIndexed", true);
            cfg.onlyChineseSub = sp.getBoolean("onlyChineseSub", false);
            cfg.onlyFavorites = sp.getBoolean("onlyFavorites", false);
            cfg.sortMode = sp.getString("sortMode", "default");
            cfg.maxAgeDays = sp.getInt("maxAgeDays", 360);
            cfg.autoTranslateChinese = sp.getBoolean("autoTranslateChinese", true);
            cfg.dailyScheduleEnabled = sp.getBoolean("dailyScheduleEnabled", false);
            cfg.maxPerActress = sp.getInt("maxPerActress", 8);
            cfg.preferredBrowserPkg = sp.getString("preferredBrowserPkg", "");
            cfg.preferredBrowserActivity = sp.getString("preferredBrowserActivity", "");
            cfg.githubRepo = sp.getString("githubRepo", BuildConfig.DEFAULT_GITHUB_REPO);
            cfg.githubToken = sp.getString("githubToken", "");
            cfg.autoCheckUpdate = sp.getBoolean("autoCheckUpdate", true);
            cfg.lastUpdateCheckMs = sp.getLong("lastUpdateCheckMs", 0L);
            cfg.searchApiProvider = sp.getString("searchApiProvider", "auto");
            cfg.searchApiKey = sp.getString("searchApiKey", "");
            cfg.themeMode = sp.getString("themeMode", "system");
            return cfg;
        }
    }

    public static void saveConfig(Context ctx, Models.PushConfig cfg) {
        if (ctx == null || cfg == null) return;
        synchronized (CONFIG_LOCK) {
            SharedPreferences sp = ctx.getApplicationContext().getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE);
            sp.edit()
                    .putString("channel", cfg.channel != null ? cfg.channel : "none")
                    .putString("tokenOrUrl", cfg.tokenOrUrl != null ? cfg.tokenOrUrl : "")
                    .putBoolean("includeUpcoming", cfg.includeUpcoming)
                    .putBoolean("onlyJableIndexed", cfg.onlyJableIndexed)
                    .putBoolean("onlyChineseSub", cfg.onlyChineseSub)
                    .putBoolean("onlyFavorites", cfg.onlyFavorites)
                    .putString("sortMode", cfg.sortMode != null ? cfg.sortMode : "default")
                    .putInt("maxAgeDays", cfg.maxAgeDays)
                    .putBoolean("autoTranslateChinese", cfg.autoTranslateChinese)
                    .putBoolean("dailyScheduleEnabled", cfg.dailyScheduleEnabled)
                    .putInt("maxPerActress", cfg.maxPerActress)
                    .putString("preferredBrowserPkg", cfg.preferredBrowserPkg != null ? cfg.preferredBrowserPkg : "")
                    .putString("preferredBrowserActivity", cfg.preferredBrowserActivity != null ? cfg.preferredBrowserActivity : "")
                    .putString("githubRepo", cfg.githubRepo != null ? cfg.githubRepo.trim() : "")
                    .putString("githubToken", cfg.githubToken != null ? cfg.githubToken.trim() : "")
                    .putBoolean("autoCheckUpdate", cfg.autoCheckUpdate)
                    .putLong("lastUpdateCheckMs", cfg.lastUpdateCheckMs)
                    .putString("searchApiProvider", cfg.searchApiProvider != null ? cfg.searchApiProvider : "auto")
                    .putString("searchApiKey", cfg.searchApiKey != null ? cfg.searchApiKey.trim() : "")
                    .putString("themeMode", cfg.themeMode != null ? cfg.themeMode : "system")
                    .apply();
        }
    }

    public static void updateLastUpdateCheckMs(Context ctx, long timestampMs) {
        if (ctx == null) return;
        synchronized (CONFIG_LOCK) {
            SharedPreferences sp = ctx.getApplicationContext().getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE);
            sp.edit().putLong("lastUpdateCheckMs", timestampMs).apply();
        }
    }
}
