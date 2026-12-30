package com.aiforone.jabletracker;

import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageInfo;
import android.net.Uri;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.provider.Settings;
import android.text.Html;
import android.util.TypedValue;
import android.view.ViewGroup;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.TextView;
import android.widget.Toast;

import androidx.appcompat.app.AlertDialog;
import androidx.appcompat.app.AppCompatActivity;
import androidx.core.content.ContextCompat;
import androidx.core.content.FileProvider;
import androidx.lifecycle.Lifecycle;
import androidx.lifecycle.LifecycleEventObserver;

import com.google.android.material.dialog.MaterialAlertDialogBuilder;
import com.google.android.material.materialswitch.MaterialSwitch;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.net.URLDecoder;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

import okhttp3.Call;
import okhttp3.OkHttpClient;
import okhttp3.Request;
import okhttp3.Response;
import okhttp3.ResponseBody;

/**
 * Zero-config public GitHub Releases updater for J助手 Android.
 * Dual-channel version lookup:
 *   1) Public GitHub REST API (/repos/{repo}/releases/latest)
 *   2) Automatic zero-rate-limit Web fallback (/releases/latest 302 + /releases/expanded_assets/<tag> + /releases/tag/<tag>)
 *      so shared proxy exit IPs hitting api.github.com 60/hr limits still update seamlessly.
 */
public class AppUpdater {

    private static final long AUTO_CHECK_INTERVAL_MS = 12L * 60L * 60L * 1000L; // 12 hours
    private static final String PREFS_NAME = "jable_tracker_prefs";
    private static final String KEY_PENDING_APK = "pending_install_apk_path";

    private static final Pattern RX_TAG_FROM_URL = Pattern.compile("/releases/tag/([^/?#]+)", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_ASSET_HREF = Pattern.compile("href=\"(/[^\"]+/releases/download/[^\"]+)\"", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_MARKDOWN_BODY = Pattern.compile("<div[^>]*class=\"[^\"]*markdown-body[^\"]*\"[^>]*>([\\s\\S]*?)</div>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_BLOCK_BREAK = Pattern.compile("</(?:p|li|h[1-6]|div|tr)>|<br\\s*/?>", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_HTML_TAG = Pattern.compile("<[^>]+>");

    private static final ExecutorService EXEC = Executors.newSingleThreadExecutor(r -> {
        Thread t = new Thread(r, "AppUpdater");
        t.setDaemon(true);
        return t;
    });
    private static final Handler MAIN = new Handler(Looper.getMainLooper());

    private static final OkHttpClient HTTP = new OkHttpClient.Builder()
            .dns(IPv4FirstDns.INSTANCE)
            .connectTimeout(12, TimeUnit.SECONDS)
            .readTimeout(30, TimeUnit.SECONDS)
            .followRedirects(true)
            .followSslRedirects(true)
            .build();

    private static final OkHttpClient HTTP_NO_REDIRECT = new OkHttpClient.Builder()
            .dns(IPv4FirstDns.INSTANCE)
            .connectTimeout(10, TimeUnit.SECONDS)
            .readTimeout(12, TimeUnit.SECONDS)
            .followRedirects(false)
            .followSslRedirects(false)
            .build();

    public static class ReleaseInfo {
        public String tagName;
        public String cleanVersion;
        public String title;
        public String body;
        public String htmlUrl;
        public String apkName;
        public String apkDownloadUrl;
        public long apkSize;
        public String channel; // "GitHub API" or "GitHub 公开页"
    }

    private static boolean isActivityAlive(AppCompatActivity activity) {
        return activity != null && !activity.isFinishing() && !activity.isDestroyed();
    }

    private static String resolvePublicRepo(Models.PushConfig config) {
        String raw = (config != null && config.githubRepo != null && !config.githubRepo.trim().isEmpty())
                ? config.githubRepo
                : BuildConfig.DEFAULT_GITHUB_REPO;
        String clean = normalizeRepo(raw);
        return clean.isEmpty() ? BuildConfig.DEFAULT_GITHUB_REPO : clean;
    }

    private static void savePendingApkPath(Context ctx, File apkFile) {
        if (ctx == null) return;
        SharedPreferences sp = ctx.getApplicationContext().getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE);
        if (apkFile == null) {
            sp.edit().remove(KEY_PENDING_APK).apply();
        } else {
            sp.edit().putString(KEY_PENDING_APK, apkFile.getAbsolutePath()).apply();
        }
    }

    private static File loadPendingApkFile(Context ctx) {
        if (ctx == null) return null;
        SharedPreferences sp = ctx.getApplicationContext().getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE);
        String path = sp.getString(KEY_PENDING_APK, "");
        if (path == null || path.trim().isEmpty()) return null;
        File f = new File(path);
        if (!f.exists() || !isValidApkFile(ctx, f, 0L)) {
            sp.edit().remove(KEY_PENDING_APK).apply();
            return null;
        }
        return f;
    }

    private static boolean isValidApkFile(Context ctx, File f, long expectedBytes) {
        if (f == null || !f.isFile() || f.length() < 100_000L) return false;
        if (expectedBytes > 0L && f.length() != expectedBytes) return false;
        try (FileInputStream fis = new FileInputStream(f)) {
            byte[] magic = new byte[2];
            int n = fis.read(magic);
            if (n != 2 || magic[0] != 'P' || magic[1] != 'K') return false;
        } catch (Exception e) {
            return false;
        }
        if (ctx != null) {
            try {
                PackageInfo pi = ctx.getPackageManager().getPackageArchiveInfo(f.getAbsolutePath(), 0);
                if (pi == null) return false;
            } catch (Exception ignored) {
                // Keep ZIP magic verification if OEM PackageManager rejects archive inspection
            }
        }
        return true;
    }

    public static void checkOnLaunchIfNeeded(AppCompatActivity activity, Models.PushConfig config) {
        if (!isActivityAlive(activity) || config == null || !config.autoCheckUpdate) return;
        long now = System.currentTimeMillis();
        if (config.lastUpdateCheckMs > 0L && (now - config.lastUpdateCheckMs) < AUTO_CHECK_INTERVAL_MS) return;
        checkForUpdate(activity, config, false);
    }

    public static void resumePendingInstallIfAny(AppCompatActivity activity) {
        if (!isActivityAlive(activity)) return;
        File apk = loadPendingApkFile(activity);
        if (apk == null) return;
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O || activity.getPackageManager().canRequestPackageInstalls()) {
            savePendingApkPath(activity, null);
            launchApkInstaller(activity, apk);
        }
    }

    public static void checkForUpdate(AppCompatActivity activity, Models.PushConfig config, boolean manual) {
        if (!isActivityAlive(activity)) return;
        final String repo = resolvePublicRepo(config);

        if (manual) {
            Toast.makeText(activity, "正在从 GitHub 公开仓库检查最新版本...", Toast.LENGTH_SHORT).show();
        }

        final Context appCtx = activity.getApplicationContext();

        EXEC.execute(() -> {
            try {
                ReleaseInfo info = fetchLatestRelease(repo);
                long now = System.currentTimeMillis();
                if (config != null) {
                    config.githubRepo = repo;
                    config.lastUpdateCheckMs = now;
                }
                WatchlistStore.updateLastUpdateCheckMs(appCtx, now);

                boolean hasNew = compareVersions(info.cleanVersion, BuildConfig.VERSION_NAME) > 0;
                MAIN.post(() -> {
                    if (!isActivityAlive(activity)) return;
                    if (hasNew) {
                        showUpdateAvailableDialog(activity, config, info);
                    } else if (manual) {
                        showUpToDateDialog(activity, config, repo, info);
                    }
                });
            } catch (Exception e) {
                if (manual) {
                    String errMsg = e.getMessage() != null ? e.getMessage() : "网络连接失败";
                    MAIN.post(() -> {
                        if (!isActivityAlive(activity)) return;
                        new MaterialAlertDialogBuilder(activity)
                                .setTitle("检查更新失败")
                                .setMessage(errMsg + "\n\n公开仓库：https://github.com/" + repo + "\n请确认当前网络可访问 github.com 后重试。")
                                .setPositiveButton("重试", (d, w) -> checkForUpdate(activity, config, true))
                                .setNeutralButton("浏览器查看", (d, w) -> BrowserLauncher.openUrl(
                                        activity, "https://github.com/" + repo + "/releases/latest", config))
                                .setNegativeButton("关闭", null)
                                .show();
                    });
                }
            }
        });
    }

    private static void showUpToDateDialog(AppCompatActivity activity, Models.PushConfig config, String repo, ReleaseInfo info) {
        if (!isActivityAlive(activity)) return;
        int dp20 = dp(activity, 20);
        int dp10 = dp(activity, 10);

        LinearLayout box = new LinearLayout(activity);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setPadding(dp20, dp10, dp20, 0);

        TextView tvInfo = new TextView(activity);
        tvInfo.setText("当前版本：v" + BuildConfig.VERSION_NAME + " (Build " + BuildConfig.VERSION_CODE + ")"
                + "\nGitHub 最新版本：" + (info != null ? info.tagName : ("v" + BuildConfig.VERSION_NAME))
                + (info != null && info.channel != null ? ("（" + info.channel + "）") : "")
                + "\n公开仓库：" + repo);
        tvInfo.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13.5f);
        tvInfo.setLineSpacing(0f, 1.25f);
        tvInfo.setTextColor(ContextCompat.getColor(activity, R.color.text_primary));
        box.addView(tvInfo);

        MaterialSwitch swAuto = new MaterialSwitch(activity);
        swAuto.setText("启动时自动静默检查新版本");
        swAuto.setChecked(config == null || config.autoCheckUpdate);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(activity, 12);
        swAuto.setLayoutParams(lp);
        swAuto.setOnCheckedChangeListener((btn, checked) -> {
            if (config != null) {
                config.autoCheckUpdate = checked;
                WatchlistStore.saveConfig(activity, config);
            }
        });
        box.addView(swAuto);

        String releaseUrl = (info != null && info.htmlUrl != null && !info.htmlUrl.isEmpty())
                ? info.htmlUrl
                : ("https://github.com/" + repo + "/releases");

        new MaterialAlertDialogBuilder(activity)
                .setTitle("已是最新版本")
                .setView(box)
                .setPositiveButton("知道了", null)
                .setNeutralButton("查看发布页", (d, w) -> BrowserLauncher.openUrl(activity, releaseUrl, config))
                .show();
    }

    /**
     * Dual-channel public GitHub Releases resolver:
     * Try REST API first; if rate-limited (403/429) or unreachable, silently fall back to
     * zero-rate-limit public HTML (/releases/latest redirect + /releases/expanded_assets/<tag>).
     */
    private static ReleaseInfo fetchLatestRelease(String repo) throws Exception {
        Exception apiErr = null;
        try {
            ReleaseInfo apiInfo = fetchViaGitHubApi(repo);
            if (apiInfo != null && apiInfo.cleanVersion != null && !apiInfo.cleanVersion.isEmpty()) {
                return apiInfo;
            }
        } catch (Exception e) {
            apiErr = e;
        }

        try {
            ReleaseInfo webInfo = fetchViaPublicWebPages(repo);
            if (webInfo != null && webInfo.cleanVersion != null && !webInfo.cleanVersion.isEmpty()) {
                return webInfo;
            }
        } catch (Exception webEx) {
            String msg = apiErr != null
                    ? ("GitHub API 失败（" + apiErr.getMessage() + "），公开网页回退亦失败（" + webEx.getMessage() + "）")
                    : webEx.getMessage();
            throw new Exception(msg, webEx);
        }
        throw new Exception("未能获取最新版本信息");
    }

    private static ReleaseInfo fetchViaGitHubApi(String repo) throws Exception {
        String apiUrl = "https://api.github.com/repos/" + repo + "/releases/latest";
        Request req = new Request.Builder()
                .url(apiUrl)
                .header("Accept", "application/vnd.github+json")
                .header("User-Agent", "JableTracker-Android/" + BuildConfig.VERSION_NAME)
                .build();

        try (Response resp = HTTP.newCall(req).execute()) {
            if (!resp.isSuccessful() || resp.body() == null) {
                throw new Exception("HTTP " + resp.code());
            }

            JSONObject obj = new JSONObject(resp.body().string());
            ReleaseInfo info = new ReleaseInfo();
            info.tagName = obj.optString("tag_name", "").trim();
            info.cleanVersion = stripVersionPrefix(info.tagName);
            info.title = obj.optString("name", info.tagName).trim();
            info.body = obj.optString("body", "").trim();
            info.htmlUrl = obj.optString("html_url", "https://github.com/" + repo + "/releases");
            info.channel = "GitHub API";

            JSONArray assets = obj.optJSONArray("assets");
            if (assets != null) {
                JSONObject preferredApk = null;
                JSONObject fallbackApk = null;
                for (int i = 0; i < assets.length(); i++) {
                    JSONObject a = assets.optJSONObject(i);
                    if (a == null) continue;
                    String name = a.optString("name", "").trim();
                    String lower = name.toLowerCase(Locale.US);
                    if (!lower.endsWith(".apk")) continue;
                    if (lower.startsWith("jabletracker-v")) {
                        preferredApk = a;
                        break;
                    }
                    if (fallbackApk == null) fallbackApk = a;
                }
                JSONObject chosen = preferredApk != null ? preferredApk : fallbackApk;
                if (chosen != null) {
                    info.apkName = chosen.optString("name", "");
                    info.apkDownloadUrl = chosen.optString("browser_download_url", "");
                    info.apkSize = chosen.optLong("size", 0L);
                }
            }
            if (info.cleanVersion.isEmpty()) {
                throw new Exception("无法解析版本号");
            }
            return info;
        }
    }

    private static ReleaseInfo fetchViaPublicWebPages(String repo) throws Exception {
        // Step 1: Resolve latest tag via zero-rate-limit HTTP 302 on /releases/latest
        String latestUrl = "https://github.com/" + repo + "/releases/latest";
        String tag = "";
        Request reqLatest = new Request.Builder()
                .url(latestUrl)
                .header("User-Agent", "JableTracker-Android/" + BuildConfig.VERSION_NAME)
                .build();
        try (Response resp = HTTP_NO_REDIRECT.newCall(reqLatest).execute()) {
            String loc = resp.header("Location", "");
            if (loc != null && !loc.isEmpty()) {
                Matcher m = RX_TAG_FROM_URL.matcher(loc);
                if (m.find()) {
                    tag = URLDecoder.decode(m.group(1).trim(), StandardCharsets.UTF_8.name());
                }
            }
            if (tag.isEmpty()) {
                Matcher m2 = RX_TAG_FROM_URL.matcher(resp.request().url().toString());
                if (m2.find()) {
                    tag = URLDecoder.decode(m2.group(1).trim(), StandardCharsets.UTF_8.name());
                }
            }
        }
        if (tag.isEmpty()) {
            throw new Exception("未能从公开 Release 页面解析最新版本号");
        }

        String encTag = URLEncoder.encode(tag, StandardCharsets.UTF_8.name());
        ReleaseInfo info = new ReleaseInfo();
        info.tagName = tag;
        info.cleanVersion = stripVersionPrefix(tag);
        info.title = "J助手 " + tag;
        info.htmlUrl = "https://github.com/" + repo + "/releases/tag/" + encTag;
        info.channel = "GitHub 公开页";

        // Step 2: Fetch expanded_assets HTML to locate exact .apk direct download URL
        String assetsUrl = "https://github.com/" + repo + "/releases/expanded_assets/" + encTag;
        String assetsHtml = httpGetText(assetsUrl);
        if (assetsHtml != null && !assetsHtml.isEmpty()) {
            String preferredHref = null;
            String fallbackHref = null;
            Matcher am = RX_ASSET_HREF.matcher(assetsHtml);
            while (am.find()) {
                String href = am.group(1);
                if (!href.toLowerCase(Locale.US).endsWith(".apk")) continue;
                int slash = href.lastIndexOf('/');
                String fname = slash >= 0 ? href.substring(slash + 1) : href;
                if (fname.toLowerCase(Locale.US).startsWith("jabletracker-v")) {
                    preferredHref = href;
                    break;
                }
                if (fallbackHref == null) fallbackHref = href;
            }
            String chosen = preferredHref != null ? preferredHref : fallbackHref;
            if (chosen != null) {
                int slash = chosen.lastIndexOf('/');
                String fname = slash >= 0 ? chosen.substring(slash + 1) : chosen;
                info.apkName = URLDecoder.decode(fname, StandardCharsets.UTF_8.name());
                info.apkDownloadUrl = "https://github.com" + chosen;
            }
        }

        // Canonical fallback URL if expanded_assets HTML structure changes
        if (info.apkDownloadUrl == null || info.apkDownloadUrl.isEmpty()) {
            info.apkName = "JableTracker-" + tag + ".apk";
            info.apkDownloadUrl = "https://github.com/" + repo + "/releases/download/" + encTag + "/"
                    + URLEncoder.encode(info.apkName, StandardCharsets.UTF_8.name());
        }

        // Step 3 (best-effort): Extract release notes from /releases/tag/<tag>
        try {
            String tagHtml = httpGetText(info.htmlUrl);
            if (tagHtml != null && !tagHtml.isEmpty()) {
                Matcher mb = RX_MARKDOWN_BODY.matcher(tagHtml);
                if (mb.find()) {
                    String raw = RX_BLOCK_BREAK.matcher(mb.group(1)).replaceAll("\n");
                    raw = RX_HTML_TAG.matcher(raw).replaceAll("");
                    String decoded = decodeHtmlEntities(raw);
                    StringBuilder sb = new StringBuilder();
                    for (String line : decoded.split("\\r?\\n")) {
                        String t = line.replaceAll("\\s+", " ").trim();
                        if (!t.isEmpty()) {
                            if (sb.length() > 0) sb.append('\n');
                            sb.append(t);
                        }
                    }
                    if (sb.length() > 0) info.body = sb.toString();
                }
            }
        } catch (Exception ignored) {
        }

        return info;
    }

    private static String httpGetText(String url) {
        Request req = new Request.Builder()
                .url(url)
                .header("User-Agent", "JableTracker-Android/" + BuildConfig.VERSION_NAME)
                .build();
        try (Response resp = HTTP.newCall(req).execute()) {
            if (resp.isSuccessful() && resp.body() != null) {
                return resp.body().string();
            }
        } catch (Exception ignored) {
        }
        return "";
    }

    @SuppressWarnings("deprecation")
    private static String decodeHtmlEntities(String s) {
        if (s == null || s.isEmpty()) return "";
        try {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N) {
                return Html.fromHtml(s, Html.FROM_HTML_MODE_LEGACY).toString();
            }
            return Html.fromHtml(s).toString();
        } catch (Exception e) {
            return s.replace("&amp;", "&").replace("&lt;", "<").replace("&gt;", ">").replace("&quot;", "\"");
        }
    }

    private static void showUpdateAvailableDialog(AppCompatActivity activity, Models.PushConfig config, ReleaseInfo info) {
        if (!isActivityAlive(activity)) return;
        String sizeStr = info.apkSize > 0
                ? String.format(Locale.US, "（约 %.1f MB）", info.apkSize / (1024.0 * 1024.0))
                : "";
        String notes = (info.body != null && !info.body.isEmpty())
                ? info.body
                : "包含最新功能优化与问题修复，建议立即升级。";

        String msg = "当前版本：v" + BuildConfig.VERSION_NAME
                + "\n最新版本：" + info.tagName + sizeStr
                + "\n\n更新内容：\n" + notes;

        MaterialAlertDialogBuilder b = new MaterialAlertDialogBuilder(activity)
                .setTitle("发现新版本 " + info.tagName)
                .setMessage(msg)
                .setNegativeButton("稍后再说", null);

        if (info.apkDownloadUrl != null && !info.apkDownloadUrl.isEmpty()) {
            b.setPositiveButton("立即下载安装", (d, w) -> startDownloadAndInstall(activity, config, info));
            b.setNeutralButton("浏览器下载", (d, w) -> BrowserLauncher.openUrl(activity, info.apkDownloadUrl, config));
        } else {
            b.setPositiveButton("前往 GitHub 查看", (d, w) -> BrowserLauncher.openUrl(activity, info.htmlUrl, config));
        }
        b.show();
    }

    private static String formatSpeed(double bytesPerSec) {
        if (bytesPerSec <= 0) return "连接中";
        if (bytesPerSec >= 1024.0 * 1024.0) {
            return String.format(Locale.US, "%.1f MB/s", bytesPerSec / (1024.0 * 1024.0));
        }
        return String.format(Locale.US, "%.0f KB/s", bytesPerSec / 1024.0);
    }

    private static void startDownloadAndInstall(AppCompatActivity activity, Models.PushConfig config, ReleaseInfo info) {
        if (!isActivityAlive(activity)) return;
        int dp20 = dp(activity, 20);
        int dp12 = dp(activity, 12);

        LinearLayout box = new LinearLayout(activity);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setPadding(dp20, dp12, dp20, dp12);

        TextView tvProgress = new TextView(activity);
        tvProgress.setText("正在连接 GitHub 下载安装包...");
        tvProgress.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13.5f);
        tvProgress.setTextColor(ContextCompat.getColor(activity, R.color.text_primary));
        box.addView(tvProgress);

        ProgressBar pb = new ProgressBar(activity, null, android.R.attr.progressBarStyleHorizontal);
        pb.setMax(100);
        pb.setIndeterminate(true);
        LinearLayout.LayoutParams pbLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        pbLp.topMargin = dp12;
        pb.setLayoutParams(pbLp);
        box.addView(pb);

        final AtomicBoolean cancelled = new AtomicBoolean(false);
        final Call[] activeCall = {null};

        AlertDialog dlg = new MaterialAlertDialogBuilder(activity)
                .setTitle("正在下载 " + info.tagName)
                .setView(box)
                .setCancelable(false)
                .setNegativeButton("取消下载", (d, w) -> {
                    cancelled.set(true);
                    if (activeCall[0] != null) activeCall[0].cancel();
                })
                .create();

        LifecycleEventObserver destroyObserver = (source, event) -> {
            if (event == Lifecycle.Event.ON_DESTROY) {
                cancelled.set(true);
                if (activeCall[0] != null) activeCall[0].cancel();
                if (dlg.isShowing()) dlg.dismiss();
            }
        };
        activity.getLifecycle().addObserver(destroyObserver);
        dlg.setOnDismissListener(d -> activity.getLifecycle().removeObserver(destroyObserver));
        dlg.show();

        final Context appCtx = activity.getApplicationContext();

        EXEC.execute(() -> {
            File outFile = null;
            try {
                File dir = new File(appCtx.getCacheDir(), "updates");
                if (!dir.exists()) dir.mkdirs();
                File[] oldFiles = dir.listFiles();
                if (oldFiles != null) {
                    for (File f : oldFiles) {
                        if (f.isFile() && f.getName().endsWith(".apk")) f.delete();
                    }
                }

                String safeVer = info.cleanVersion.replaceAll("[^A-Za-z0-9._-]", "");
                if (safeVer.isEmpty()) safeVer = "latest";
                outFile = new File(dir, "jable-tracker-" + safeVer + ".apk");

                long expectedBytes = downloadPublicApkWithRetry(info, outFile, cancelled, activeCall, (curBytes, totBytes, bps) -> {
                    MAIN.post(() -> {
                        if (!isActivityAlive(activity) || !dlg.isShowing()) return;
                        String speed = formatSpeed(bps);
                        if (totBytes > 0) {
                            int pct = (int) Math.min(100, (curBytes * 100L) / totBytes);
                            pb.setIndeterminate(false);
                            pb.setProgress(pct);
                            tvProgress.setText(String.format(Locale.US,
                                    "已下载 %d%%（%.2f MB / %.2f MB · %s）",
                                    pct,
                                    curBytes / (1024.0 * 1024.0),
                                    totBytes / (1024.0 * 1024.0),
                                    speed));
                        } else {
                            tvProgress.setText(String.format(Locale.US,
                                    "已下载 %.2f MB（%s）...",
                                    curBytes / (1024.0 * 1024.0),
                                    speed));
                        }
                    });
                });

                if (!isValidApkFile(appCtx, outFile, expectedBytes)) {
                    throw new Exception("安装包校验失败（文件不完整或非有效 APK），请重试");
                }

                final File downloadedApk = outFile;
                MAIN.post(() -> {
                    if (dlg.isShowing()) dlg.dismiss();
                    if (!isActivityAlive(activity)) return;
                    installOrRequestPermission(activity, downloadedApk);
                });
            } catch (Exception e) {
                if (outFile != null && outFile.exists()) outFile.delete();
                MAIN.post(() -> {
                    if (dlg.isShowing()) dlg.dismiss();
                    if (cancelled.get() || !isActivityAlive(activity)) return;
                    new MaterialAlertDialogBuilder(activity)
                            .setTitle("下载更新失败")
                            .setMessage((e.getMessage() != null ? e.getMessage() : "网络中断")
                                    + "\n\n可重试或改用浏览器从 GitHub 直接下载。")
                            .setPositiveButton("重试", (d, w) -> startDownloadAndInstall(activity, config, info))
                            .setNeutralButton("浏览器下载", (d, w) -> BrowserLauncher.openUrl(
                                    activity,
                                    (info.apkDownloadUrl != null && !info.apkDownloadUrl.isEmpty()) ? info.apkDownloadUrl : info.htmlUrl,
                                    config))
                            .setNegativeButton("关闭", null)
                            .show();
                });
            }
        });
    }

    private interface DownloadProgressCb {
        void onProgress(long readBytes, long totalBytes, double bytesPerSec);
    }

    private static long downloadPublicApkWithRetry(
            ReleaseInfo info,
            File outFile,
            AtomicBoolean cancelled,
            Call[] activeCall,
            DownloadProgressCb cb
    ) throws Exception {
        Exception lastErr = null;
        for (int attempt = 1; attempt <= 2; attempt++) {
            if (cancelled.get()) throw new Exception("已取消下载");
            try {
                Request req = new Request.Builder()
                        .url(info.apkDownloadUrl)
                        .header("User-Agent", "JableTracker-Android/" + BuildConfig.VERSION_NAME)
                        .build();
                Call call = HTTP.newCall(req);
                activeCall[0] = call;

                try (Response resp = call.execute()) {
                    if (!resp.isSuccessful() || resp.body() == null) {
                        throw new Exception("下载失败（HTTP " + resp.code() + "）");
                    }
                    ResponseBody body = resp.body();
                    long total = body.contentLength() > 0 ? body.contentLength() : info.apkSize;

                    try (InputStream in = body.byteStream();
                         FileOutputStream fos = new FileOutputStream(outFile)) {
                        byte[] buf = new byte[32768];
                        long readTotal = 0;
                        long startMs = System.currentTimeMillis();
                        long lastUi = 0;
                        int n;
                        while ((n = in.read(buf)) != -1) {
                            if (cancelled.get()) throw new Exception("已取消下载");
                            fos.write(buf, 0, n);
                            readTotal += n;

                            long now = System.currentTimeMillis();
                            if (now - lastUi >= 120) {
                                lastUi = now;
                                long elapsed = Math.max(1L, now - startMs);
                                double bps = (readTotal * 1000.0) / elapsed;
                                if (cb != null) cb.onProgress(readTotal, total, bps);
                            }
                        }
                        fos.flush();
                        long totalElapsed = Math.max(1L, System.currentTimeMillis() - startMs);
                        if (cb != null) cb.onProgress(readTotal, total, (readTotal * 1000.0) / totalElapsed);
                    }
                    return total;
                }
            } catch (Exception e) {
                if (cancelled.get()) throw e;
                lastErr = e;
                if (outFile.exists()) outFile.delete();
                if (attempt < 2) {
                    try { Thread.sleep(700L); } catch (InterruptedException ignored) {}
                }
            }
        }
        throw lastErr != null ? lastErr : new Exception("下载失败");
    }

    private static void installOrRequestPermission(AppCompatActivity activity, File apkFile) {
        if (!isActivityAlive(activity)) return;
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && !activity.getPackageManager().canRequestPackageInstalls()) {
            savePendingApkPath(activity, apkFile);
            new MaterialAlertDialogBuilder(activity)
                    .setTitle("需要安装权限")
                    .setMessage("安装包已下载完成！首次在应用内升级需要开启「允许安装来自此来源的应用」，开启后返回本页面将自动开始安装。")
                    .setPositiveButton("前往开启", (d, w) -> {
                        try {
                            Intent intent = new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                                    Uri.parse("package:" + activity.getPackageName()));
                            activity.startActivity(intent);
                        } catch (Exception e) {
                            Toast.makeText(activity, "无法打开权限设置页：" + e.getMessage(), Toast.LENGTH_LONG).show();
                        }
                    })
                    .setNegativeButton("取消", (d, w) -> savePendingApkPath(activity, null))
                    .show();
            return;
        }
        savePendingApkPath(activity, null);
        launchApkInstaller(activity, apkFile);
    }

    private static void launchApkInstaller(Context ctx, File apkFile) {
        if (!isValidApkFile(ctx, apkFile, 0L)) {
            Toast.makeText(ctx, "安装包不存在或已损坏，请重新下载", Toast.LENGTH_LONG).show();
            return;
        }
        try {
            Uri uri = FileProvider.getUriForFile(ctx, ctx.getPackageName() + ".fileprovider", apkFile);
            Intent intent = new Intent(Intent.ACTION_VIEW);
            intent.setDataAndType(uri, "application/vnd.android.package-archive");
            intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_ACTIVITY_NEW_TASK);
            ctx.startActivity(intent);
        } catch (Exception e) {
            Toast.makeText(ctx, "无法拉起系统安装器：" + e.getMessage(), Toast.LENGTH_LONG).show();
        }
    }

    public static String normalizeRepo(String raw) {
        if (raw == null) return "";
        String s = raw.trim();
        if (s.isEmpty()) return "";
        s = s.replaceFirst("^https?://(www\\.)?github\\.com/", "");
        s = s.replaceFirst("\\.git$", "");
        while (s.startsWith("/")) s = s.substring(1);
        while (s.endsWith("/")) s = s.substring(0, s.length() - 1);
        String[] parts = s.split("/");
        if (parts.length >= 2 && !parts[0].isEmpty() && !parts[1].isEmpty()) {
            return parts[0] + "/" + parts[1];
        }
        return "";
    }

    private static String stripVersionPrefix(String tag) {
        if (tag == null) return "";
        String s = tag.trim();
        if (s.startsWith("v") || s.startsWith("V")) s = s.substring(1);
        return s.trim();
    }

    /**
     * SemVer-aware version comparison: 1.6.7-beta1 < 1.6.7, 1.6.7-beta1 < 1.6.7-rc1.
     */
    public static int compareVersions(String v1, String v2) {
        String s1 = stripVersionPrefix(v1);
        String s2 = stripVersionPrefix(v2);

        String core1 = s1;
        String pre1 = "";
        int dash1 = s1.indexOf('-');
        if (dash1 > 0) {
            core1 = s1.substring(0, dash1);
            pre1 = s1.substring(dash1 + 1).trim().toLowerCase(Locale.US);
        }

        String core2 = s2;
        String pre2 = "";
        int dash2 = s2.indexOf('-');
        if (dash2 > 0) {
            core2 = s2.substring(0, dash2);
            pre2 = s2.substring(dash2 + 1).trim().toLowerCase(Locale.US);
        }

        String[] a = core1.split("\\.");
        String[] b = core2.split("\\.");
        int len = Math.max(a.length, b.length);
        for (int i = 0; i < len; i++) {
            int n1 = i < a.length ? parseIntSafe(a[i]) : 0;
            int n2 = i < b.length ? parseIntSafe(b[i]) : 0;
            if (n1 != n2) return Integer.compare(n1, n2);
        }
        if (pre1.isEmpty() && pre2.isEmpty()) return 0;
        if (pre1.isEmpty()) return 1;
        if (pre2.isEmpty()) return -1;
        return pre1.compareTo(pre2);
    }

    private static int parseIntSafe(String s) {
        if (s == null) return 0;
        String digits = s.replaceAll("[^0-9]", "");
        if (digits.isEmpty()) return 0;
        try {
            return Integer.parseInt(digits);
        } catch (NumberFormatException e) {
            return 0;
        }
    }

    private static int dp(Context ctx, int dp) {
        return Math.round(dp * ctx.getResources().getDisplayMetrics().density);
    }
}
