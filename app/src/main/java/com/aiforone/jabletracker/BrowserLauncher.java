package com.aiforone.jabletracker;

import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.net.Uri;
import android.os.Build;
import android.widget.Toast;

import com.google.android.material.dialog.MaterialAlertDialogBuilder;

import java.util.ArrayList;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

public class BrowserLauncher {

    public static class BrowserEntry {
        public final String packageName;
        public final String activityName;
        public final String label;

        public BrowserEntry(String packageName, String activityName, String label) {
            this.packageName = packageName;
            this.activityName = activityName;
            this.label = label;
        }
    }

    /**
     * Directly invoke Android's default browser via Intent.ACTION_VIEW.
     */
    public static void openInDefaultBrowser(Context ctx, String url) {
        if (ctx == null || url == null || url.trim().isEmpty()) return;
        String cleanUrl = url.trim();
        try {
            Intent intent = new Intent(Intent.ACTION_VIEW, Uri.parse(cleanUrl));
            intent.addCategory(Intent.CATEGORY_BROWSABLE);
            intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            ctx.startActivity(intent);
        } catch (Exception e) {
            try {
                Intent fallback = new Intent(Intent.ACTION_VIEW, Uri.parse(cleanUrl));
                fallback.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
                ctx.startActivity(fallback);
            } catch (Exception ex) {
                Toast.makeText(ctx, "未找到可用的浏览器：" + ex.getMessage(), Toast.LENGTH_LONG).show();
            }
        }
    }

    /**
     * Open a URL in an external browser app.
     * If a preferred browser is configured and still installed, launch it directly;
     * otherwise invoke the phone's default browser via Intent.ACTION_VIEW.
     */
    public static void openUrl(Context ctx, String url, Models.PushConfig config) {
        if (ctx == null || url == null || url.trim().isEmpty()) return;
        String cleanUrl = url.trim();

        if (config != null && config.preferredBrowserPkg != null && !config.preferredBrowserPkg.trim().isEmpty()) {
            String prefPkg = config.preferredBrowserPkg.trim();
            String prefAct = config.preferredBrowserActivity != null ? config.preferredBrowserActivity.trim() : "";
            if (launchExternalBrowser(ctx, cleanUrl, prefPkg, prefAct)) {
                return;
            }
            // Remembered browser was uninstalled or unavailable; reset and fall back to default browser.
            config.preferredBrowserPkg = "";
            config.preferredBrowserActivity = "";
            WatchlistStore.saveConfig(ctx, config);
        }

        openInDefaultBrowser(ctx, cleanUrl);
    }

    /**
     * Show a dialog to configure the preferred browser (or follow system default).
     */
    public static void showBrowserPreferenceDialog(Context ctx, Models.PushConfig config) {
        List<BrowserEntry> browsers = queryInstalledBrowsers(ctx);
        List<String> labels = new ArrayList<>();
        labels.add("跟随手机默认浏览器直接打开（推荐）");
        int checkedIndex = 0;
        String savedPkg = (config != null && config.preferredBrowserPkg != null) ? config.preferredBrowserPkg.trim() : "";

        for (int i = 0; i < browsers.size(); i++) {
            BrowserEntry b = browsers.get(i);
            labels.add(b.label + " (" + b.packageName + ")");
            if (!savedPkg.isEmpty() && savedPkg.equals(b.packageName)) {
                checkedIndex = i + 1;
            }
        }

        final int[] selected = {checkedIndex};
        new MaterialAlertDialogBuilder(ctx)
                .setTitle("跳转浏览器设置")
                .setSingleChoiceItems(labels.toArray(new String[0]), checkedIndex, (d, which) -> selected[0] = which)
                .setPositiveButton("保存", (d, w) -> {
                    if (config == null) return;
                    if (selected[0] == 0) {
                        config.preferredBrowserPkg = "";
                        config.preferredBrowserActivity = "";
                        WatchlistStore.saveConfig(ctx, config);
                        Toast.makeText(ctx, "已设为：跟随手机默认浏览器直接打开", Toast.LENGTH_SHORT).show();
                    } else {
                        BrowserEntry picked = browsers.get(selected[0] - 1);
                        config.preferredBrowserPkg = picked.packageName;
                        config.preferredBrowserActivity = picked.activityName;
                        WatchlistStore.saveConfig(ctx, config);
                        Toast.makeText(ctx, "已设为默认使用「" + picked.label + "」打开", Toast.LENGTH_SHORT).show();
                    }
                })
                .setNegativeButton("取消", null)
                .show();
    }

    public static List<BrowserEntry> queryInstalledBrowsers(Context ctx) {
        PackageManager pm = ctx.getPackageManager();
        String selfPkg = ctx.getPackageName();

        Intent probeHttps = new Intent(Intent.ACTION_VIEW, Uri.parse("https://example.com"));
        probeHttps.addCategory(Intent.CATEGORY_BROWSABLE);
        List<ResolveInfo> resolved = queryActivities(pm, probeHttps);

        if (resolved.isEmpty()) {
            Intent probeHttp = new Intent(Intent.ACTION_VIEW, Uri.parse("http://example.com"));
            probeHttp.addCategory(Intent.CATEGORY_BROWSABLE);
            resolved = queryActivities(pm, probeHttp);
        }

        Map<String, ResolveInfo> dedup = new LinkedHashMap<>();
        for (ResolveInfo ri : resolved) {
            if (ri == null || ri.activityInfo == null) continue;
            if (!ri.activityInfo.exported) continue;
            String pkg = ri.activityInfo.packageName;
            if (pkg == null || pkg.isEmpty() || pkg.equals(selfPkg) || "android".equals(pkg)) continue;

            ResolveInfo existing = dedup.get(pkg);
            if (existing == null) {
                dedup.put(pkg, ri);
            } else {
                String oldName = existing.activityInfo.name != null ? existing.activityInfo.name.toLowerCase(Locale.US) : "";
                String newName = ri.activityInfo.name != null ? ri.activityInfo.name.toLowerCase(Locale.US) : "";
                boolean oldLooksAux = oldName.contains("customtab") || oldName.contains("incognito") || oldName.contains("webapp");
                boolean newLooksAux = newName.contains("customtab") || newName.contains("incognito") || newName.contains("webapp");
                if (oldLooksAux && !newLooksAux) {
                    dedup.put(pkg, ri);
                }
            }
        }

        List<BrowserEntry> result = new ArrayList<>();
        for (ResolveInfo ri : dedup.values()) {
            CharSequence rawLabel = ri.loadLabel(pm);
            String label = (rawLabel != null && rawLabel.length() > 0)
                    ? rawLabel.toString().trim()
                    : ri.activityInfo.packageName;
            result.add(new BrowserEntry(
                    ri.activityInfo.packageName,
                    ri.activityInfo.name,
                    label
            ));
        }

        Collections.sort(result, (a, b) -> a.label.compareToIgnoreCase(b.label));
        return result;
    }

    private static List<ResolveInfo> queryActivities(PackageManager pm, Intent intent) {
        try {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                return pm.queryIntentActivities(intent, PackageManager.ResolveInfoFlags.of(PackageManager.MATCH_ALL));
            } else {
                return pm.queryIntentActivities(intent, PackageManager.MATCH_ALL);
            }
        } catch (Exception e) {
            return new ArrayList<>();
        }
    }

    private static boolean launchExternalBrowser(Context ctx, String url, String pkg, String activityName) {
        try {
            Intent intent = new Intent(Intent.ACTION_VIEW, Uri.parse(url));
            intent.addCategory(Intent.CATEGORY_BROWSABLE);
            intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            if (activityName != null && !activityName.isEmpty()) {
                intent.setClassName(pkg, activityName);
            } else {
                intent.setPackage(pkg);
            }
            ctx.startActivity(intent);
            return true;
        } catch (Exception e) {
            try {
                Intent fallback = new Intent(Intent.ACTION_VIEW, Uri.parse(url));
                fallback.addCategory(Intent.CATEGORY_BROWSABLE);
                fallback.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
                fallback.setPackage(pkg);
                ctx.startActivity(fallback);
                return true;
            } catch (Exception ignored) {
                return false;
            }
        }
    }
}
