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
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;

public class WatchlistStore {

    private static final String WATCHLIST_FILE = "watchlist.json";
    private static final String PREFS_NAME = "jable_tracker_prefs";

    public static class WatchlistState {
        public List<Models.ActressInfo> actresses = new ArrayList<>();
        public Set<String> seenCodes = new HashSet<>();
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
                writeText(file, json);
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
            JSONArray arr = root.optJSONArray("top20");
            if (arr != null) {
                for (int i = 0; i < arr.length(); i++) {
                    JSONObject o = arr.optJSONObject(i);
                    if (o == null) continue;
                    state.actresses.add(new Models.ActressInfo(
                            i + 1,
                            o.optString("name", ""),
                            o.optString("jpName", ""),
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
        } catch (Exception e) {
            e.printStackTrace();
        }
        return state;
    }

    public static synchronized void save(Context ctx, WatchlistState state) {
        try {
            JSONObject root = new JSONObject();
            JSONArray topArr = new JSONArray();
            for (int i = 0; i < state.actresses.size(); i++) {
                Models.ActressInfo a = state.actresses.get(i);
                a.rank = i + 1;
                JSONObject o = new JSONObject();
                o.put("rank", a.rank);
                o.put("name", a.name);
                o.put("jpName", a.jpName);
                o.put("modelUrl", a.modelUrl);
                topArr.put(o);
            }
            root.put("top20", topArr);

            List<String> sortedCodes = new ArrayList<>(state.seenCodes);
            Collections.sort(sortedCodes);
            JSONArray seenArr = new JSONArray();
            for (String c : sortedCodes) seenArr.put(c);
            root.put("seenVideoCodes", seenArr);

            File file = new File(ctx.getFilesDir(), WATCHLIST_FILE);
            writeText(file, root.toString(2));
        } catch (Exception e) {
            e.printStackTrace();
        }
    }

    private static void writeText(File file, String content) throws Exception {
        try (FileOutputStream fos = new FileOutputStream(file)) {
            fos.write(content.getBytes(StandardCharsets.UTF_8));
        }
    }

    public static Models.PushConfig loadConfig(Context ctx) {
        SharedPreferences sp = ctx.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE);
        Models.PushConfig cfg = new Models.PushConfig();
        cfg.channel = sp.getString("channel", "none");
        cfg.tokenOrUrl = sp.getString("tokenOrUrl", "");
        cfg.includeUpcoming = sp.getBoolean("includeUpcoming", true);
        cfg.onlyJableIndexed = sp.getBoolean("onlyJableIndexed", true);
        cfg.autoTranslateChinese = sp.getBoolean("autoTranslateChinese", true);
        cfg.dailyScheduleEnabled = sp.getBoolean("dailyScheduleEnabled", false);
        cfg.maxPerActress = sp.getInt("maxPerActress", 8);
        cfg.preferredBrowserPkg = sp.getString("preferredBrowserPkg", "");
        cfg.preferredBrowserActivity = sp.getString("preferredBrowserActivity", "");
        cfg.githubRepo = sp.getString("githubRepo", BuildConfig.DEFAULT_GITHUB_REPO);
        cfg.githubToken = sp.getString("githubToken", "");
        cfg.autoCheckUpdate = sp.getBoolean("autoCheckUpdate", true);
        cfg.lastUpdateCheckMs = sp.getLong("lastUpdateCheckMs", 0L);
        return cfg;
    }

    public static void saveConfig(Context ctx, Models.PushConfig cfg) {
        SharedPreferences sp = ctx.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE);
        sp.edit()
                .putString("channel", cfg.channel)
                .putString("tokenOrUrl", cfg.tokenOrUrl)
                .putBoolean("includeUpcoming", cfg.includeUpcoming)
                .putBoolean("onlyJableIndexed", cfg.onlyJableIndexed)
                .putBoolean("autoTranslateChinese", cfg.autoTranslateChinese)
                .putBoolean("dailyScheduleEnabled", cfg.dailyScheduleEnabled)
                .putInt("maxPerActress", cfg.maxPerActress)
                .putString("preferredBrowserPkg", cfg.preferredBrowserPkg != null ? cfg.preferredBrowserPkg : "")
                .putString("preferredBrowserActivity", cfg.preferredBrowserActivity != null ? cfg.preferredBrowserActivity : "")
                .putString("githubRepo", cfg.githubRepo != null ? cfg.githubRepo.trim() : "")
                .putString("githubToken", cfg.githubToken != null ? cfg.githubToken.trim() : "")
                .putBoolean("autoCheckUpdate", cfg.autoCheckUpdate)
                .putLong("lastUpdateCheckMs", cfg.lastUpdateCheckMs)
                .apply();
    }
}
