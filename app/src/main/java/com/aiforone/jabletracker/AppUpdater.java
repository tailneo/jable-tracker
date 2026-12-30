package com.aiforone.jabletracker;

import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.net.Uri;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.provider.Settings;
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

import com.google.android.material.button.MaterialButton;
import com.google.android.material.dialog.MaterialAlertDialogBuilder;
import com.google.android.material.materialswitch.MaterialSwitch;
import com.google.android.material.textfield.TextInputEditText;
import com.google.android.material.textfield.TextInputLayout;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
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

public class AppUpdater {

    private static final long AUTO_CHECK_INTERVAL_MS = 12L * 60L * 60L * 1000L; // 12 hours
    private static final String PREFS_NAME = "jable_tracker_prefs";
    private static final String KEY_PENDING_APK = "pending_install_apk_path";
    private static final String INVITE_PREFIX = "JABLE-UPDATE::";
    private static final Pattern INVITE_PATTERN = Pattern.compile("JABLE-UPDATE::([A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)::([A-Za-z0-9_\\-]*)");
    private static final Pattern RAW_TOKEN_PATTERN = Pattern.compile("\\b(github_pat_[A-Za-z0-9_]+|ghp_[A-Za-z0-9_]+)\\b");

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

    public static class ReleaseInfo {
        public String tagName;
        public String cleanVersion;
        public String title;
        public String body;
        public String htmlUrl;
        public String apkName;
        public String apkDownloadUrl;
        public String apkApiUrl;
        public long apkSize;
    }

    private static class ParsedInvite {
        final String repo;
        final String token;

        ParsedInvite(String repo, String token) {
            this.repo = repo;
            this.token = token;
        }
    }

    private static boolean isActivityAlive(AppCompatActivity activity) {
        return activity != null && !activity.isFinishing() && !activity.isDestroyed();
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
        if (!f.exists() || !isValidApkFile(f)) {
            sp.edit().remove(KEY_PENDING_APK).apply();
            return null;
        }
        return f;
    }

    private static boolean isValidApkFile(File f) {
        if (f == null || !f.isFile() || f.length() < 1024L) return false;
        try (FileInputStream fis = new FileInputStream(f)) {
            byte[] magic = new byte[2];
            int n = fis.read(magic);
            return n == 2 && magic[0] == 'P' && magic[1] == 'K';
        } catch (Exception e) {
            return false;
        }
    }

    public static void checkOnLaunchIfNeeded(AppCompatActivity activity, Models.PushConfig config) {
        if (!isActivityAlive(activity) || config == null || !config.autoCheckUpdate) return;
        String repo = normalizeRepo(config.githubRepo);
        if (repo.isEmpty()) return;
        long now = System.currentTimeMillis();
        if (now - config.lastUpdateCheckMs < AUTO_CHECK_INTERVAL_MS) return;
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

    private static ParsedInvite detectInviteInClipboard(Context ctx, String fallbackRepo) {
        try {
            ClipboardManager cm = (ClipboardManager) ctx.getSystemService(Context.CLIPBOARD_SERVICE);
            if (cm == null || !cm.hasPrimaryClip()) return null;
            ClipData clip = cm.getPrimaryClip();
            if (clip == null || clip.getItemCount() == 0) return null;
            CharSequence cs = clip.getItemAt(0).coerceToText(ctx);
            if (cs == null) return null;
            return parseInviteText(cs.toString(), fallbackRepo);
        } catch (Exception e) {
            return null;
        }
    }

    private static ParsedInvite parseInviteText(String text, String fallbackRepo) {
        if (text == null || text.trim().isEmpty()) return null;
        Matcher m = INVITE_PATTERN.matcher(text);
        if (m.find()) {
            return new ParsedInvite(m.group(1).trim(), m.group(2).trim());
        }
        Matcher tm = RAW_TOKEN_PATTERN.matcher(text);
        if (tm.find()) {
            String repo = normalizeRepo(fallbackRepo);
            if (repo.isEmpty()) repo = normalizeRepo(BuildConfig.DEFAULT_GITHUB_REPO);
            return new ParsedInvite(repo, tm.group(1).trim());
        }
        return null;
    }

    private static void copyShareInvite(Context ctx, Models.PushConfig config) {
        String repo = normalizeRepo(config.githubRepo);
        String token = config.githubToken != null ? config.githubToken.trim() : "";
        if (repo.isEmpty()) {
            Toast.makeText(ctx, "请先填写并保存 GitHub 仓库", Toast.LENGTH_SHORT).show();
            return;
        }
        String shareMsg = "【J助手 · 好友更新口令】\n"
                + "复制整段消息后，打开 App → 右上角 ⋮ → 检查应用更新，即可一键开启自动更新：\n"
                + INVITE_PREFIX + repo + "::" + token;
        ClipboardManager cm = (ClipboardManager) ctx.getSystemService(Context.CLIPBOARD_SERVICE);
        if (cm != null) {
            cm.setPrimaryClip(ClipData.newPlainText("jable_update_invite", shareMsg));
            Toast.makeText(ctx, "已复制好友分享口令，直接发给微信好友即可", Toast.LENGTH_LONG).show();
        }
    }

    public static void showRepoSettingsDialog(AppCompatActivity activity, Models.PushConfig config, boolean checkAfterSave) {
        if (!isActivityAlive(activity)) return;
        int dp16 = dp(activity, 16);
        int dp10 = dp(activity, 10);

        LinearLayout layout = new LinearLayout(activity);
        layout.setOrientation(LinearLayout.VERTICAL);
        layout.setPadding(dp16, dp10, dp16, 0);

        TextView tvVer = new TextView(activity);
        tvVer.setText("当前安装版本：v" + BuildConfig.VERSION_NAME + " (Build " + BuildConfig.VERSION_CODE + ")");
        tvVer.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13);
        tvVer.setTextColor(ContextCompat.getColor(activity, R.color.text_secondary));
        layout.addView(tvVer);

        TextInputLayout tilRepo = new TextInputLayout(activity, null,
                com.google.android.material.R.attr.textInputOutlinedStyle);
        tilRepo.setHint("GitHub 仓库（格式：用户名/仓库名）");
        LinearLayout.LayoutParams lp1 = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp1.topMargin = dp10;
        tilRepo.setLayoutParams(lp1);

        TextInputEditText etRepo = new TextInputEditText(tilRepo.getContext());
        etRepo.setSingleLine(true);
        etRepo.setText(config.githubRepo != null ? config.githubRepo : "");
        tilRepo.addView(etRepo);
        layout.addView(tilRepo);

        TextInputLayout tilToken = new TextInputLayout(activity, null,
                com.google.android.material.R.attr.textInputOutlinedStyle);
        tilToken.setHint("私密更新密钥（粘贴 Token 或整段好友口令，公开仓库可留空）");
        LinearLayout.LayoutParams lp2 = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp2.topMargin = dp10;
        tilToken.setLayoutParams(lp2);

        TextInputEditText etToken = new TextInputEditText(tilToken.getContext());
        etToken.setSingleLine(true);
        etToken.setText(config.githubToken != null ? config.githubToken : "");
        tilToken.addView(etToken);
        layout.addView(tilToken);

        LinearLayout btnRow = new LinearLayout(activity);
        btnRow.setOrientation(LinearLayout.HORIZONTAL);
        LinearLayout.LayoutParams lpBtns = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lpBtns.topMargin = dp(activity, 6);
        btnRow.setLayoutParams(lpBtns);

        MaterialButton btnPaste = new MaterialButton(activity, null,
                com.google.android.material.R.attr.materialButtonOutlinedStyle);
        btnPaste.setText("从剪贴板粘贴口令");
        btnPaste.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12.5f);
        btnPaste.setOnClickListener(v -> {
            ParsedInvite inv = detectInviteInClipboard(activity, etRepo.getText() != null ? etRepo.getText().toString() : "");
            if (inv != null) {
                if (!inv.repo.isEmpty()) etRepo.setText(inv.repo);
                etToken.setText(inv.token);
                Toast.makeText(activity, "已自动识别并填入更新配置", Toast.LENGTH_SHORT).show();
            } else {
                Toast.makeText(activity, "剪贴板中未检测到有效口令或 Token", Toast.LENGTH_SHORT).show();
            }
        });
        btnRow.addView(btnPaste);

        MaterialSwitch swAuto = new MaterialSwitch(activity);
        swAuto.setText("打开 App 时每天自动静默检查新版本");
        swAuto.setChecked(config.autoCheckUpdate);
        LinearLayout.LayoutParams lp3 = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp3.topMargin = dp10;
        swAuto.setLayoutParams(lp3);

        layout.addView(btnRow);
        layout.addView(swAuto);

        TextView tvHint = new TextView(activity);
        tvHint.setText("提示：私有仓库需填写只读更新密钥（Contents: Read-only）。填好后可点「复制口令给朋友」一键分享。");
        tvHint.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12);
        tvHint.setTextColor(ContextCompat.getColor(activity, R.color.text_secondary));
        LinearLayout.LayoutParams lp4 = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp4.topMargin = dp(activity, 8);
        tvHint.setLayoutParams(lp4);
        layout.addView(tvHint);

        MaterialAlertDialogBuilder builder = new MaterialAlertDialogBuilder(activity)
                .setTitle("GitHub 自动更新设置")
                .setView(layout)
                .setPositiveButton(checkAfterSave ? "保存并检查更新" : "保存设置", (d, w) -> {
                    String rawRepo = etRepo.getText() != null ? etRepo.getText().toString().trim() : "";
                    String rawToken = etToken.getText() != null ? etToken.getText().toString().trim() : "";
                    ParsedInvite parsed = parseInviteText(rawToken, rawRepo);
                    if (parsed != null) {
                        if (!parsed.repo.isEmpty()) rawRepo = parsed.repo;
                        rawToken = parsed.token;
                    }
                    String cleanRepo = normalizeRepo(rawRepo);
                    config.githubRepo = cleanRepo;
                    config.githubToken = rawToken;
                    config.autoCheckUpdate = swAuto.isChecked();
                    WatchlistStore.saveConfig(activity, config);
                    if (cleanRepo.isEmpty()) {
                        Toast.makeText(activity, "已清空 GitHub 仓库配置", Toast.LENGTH_SHORT).show();
                    } else if (checkAfterSave) {
                        checkForUpdate(activity, config, true);
                    } else {
                        Toast.makeText(activity, "更新源已保存：" + cleanRepo, Toast.LENGTH_SHORT).show();
                    }
                })
                .setNegativeButton("取消", null);

        if (!normalizeRepo(config.githubRepo).isEmpty()) {
            builder.setNeutralButton("复制口令给朋友", (d, w) -> copyShareInvite(activity, config));
        }

        builder.show();
    }

    private static void showPrivateInvitePrompt(AppCompatActivity activity, Models.PushConfig config) {
        if (!isActivityAlive(activity)) return;
        ParsedInvite clipInv = detectInviteInClipboard(activity, config.githubRepo);
        if (clipInv != null && !clipInv.repo.isEmpty()) {
            new MaterialAlertDialogBuilder(activity)
                    .setTitle("检测到好友更新口令")
                    .setMessage("已从剪贴板识别到更新源（仓库：" + clipInv.repo + "），是否一键导入并检查最新版本？")
                    .setPositiveButton("一键导入并检查", (d, w) -> {
                        config.githubRepo = clipInv.repo;
                        config.githubToken = clipInv.token;
                        WatchlistStore.saveConfig(activity, config);
                        checkForUpdate(activity, config, true);
                    })
                    .setNeutralButton("手动设置", (d, w) -> showRepoSettingsDialog(activity, config, true))
                    .setNegativeButton("取消", null)
                    .show();
            return;
        }

        int dp16 = dp(activity, 16);
        int dp10 = dp(activity, 10);
        LinearLayout box = new LinearLayout(activity);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setPadding(dp16, dp10, dp16, 0);

        TextView tvMsg = new TextView(activity);
        tvMsg.setText("当前为私密分享版，请输入分享者提供的「好友更新口令」或只读 Token（仅需填写一次，之后自动更新）：");
        tvMsg.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13.5f);
        tvMsg.setTextColor(ContextCompat.getColor(activity, R.color.text_primary));
        box.addView(tvMsg);

        TextInputLayout til = new TextInputLayout(activity, null,
                com.google.android.material.R.attr.textInputOutlinedStyle);
        til.setHint("粘贴口令或 github_pat_...");
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp10;
        til.setLayoutParams(lp);

        TextInputEditText et = new TextInputEditText(til.getContext());
        et.setSingleLine(true);
        til.addView(et);
        box.addView(til);

        new MaterialAlertDialogBuilder(activity)
                .setTitle("开启私密自动更新")
                .setView(box)
                .setPositiveButton("确定并检查更新", (d, w) -> {
                    String raw = et.getText() != null ? et.getText().toString().trim() : "";
                    if (raw.isEmpty()) {
                        Toast.makeText(activity, "请先粘贴更新口令或 Token", Toast.LENGTH_SHORT).show();
                        return;
                    }
                    ParsedInvite parsed = parseInviteText(raw, config.githubRepo);
                    if (parsed != null) {
                        if (!parsed.repo.isEmpty()) config.githubRepo = parsed.repo;
                        config.githubToken = parsed.token;
                    } else {
                        config.githubToken = raw;
                    }
                    WatchlistStore.saveConfig(activity, config);
                    checkForUpdate(activity, config, true);
                })
                .setNeutralButton("高级设置", (d, w) -> showRepoSettingsDialog(activity, config, true))
                .setNegativeButton("稍后再说", null)
                .show();
    }

    public static void checkForUpdate(AppCompatActivity activity, Models.PushConfig config, boolean manual) {
        if (!isActivityAlive(activity)) return;
        String repo = normalizeRepo(config != null ? config.githubRepo : "");
        if (repo.isEmpty()) {
            if (manual) {
                showRepoSettingsDialog(activity, config, true);
            }
            return;
        }

        String currentToken = config != null && config.githubToken != null ? config.githubToken.trim() : "";
        if (manual && currentToken.isEmpty()) {
            ParsedInvite clipInv = detectInviteInClipboard(activity, repo);
            if (clipInv != null && !clipInv.token.isEmpty()) {
                showPrivateInvitePrompt(activity, config);
                return;
            }
        }

        if (manual) {
            Toast.makeText(activity, "正在连接 GitHub 检查最新版本...", Toast.LENGTH_SHORT).show();
        }

        final String token = currentToken;
        final Context appCtx = activity.getApplicationContext();

        EXEC.execute(() -> {
            try {
                ReleaseInfo info = fetchLatestRelease(repo, token);
                long now = System.currentTimeMillis();
                if (config != null) config.lastUpdateCheckMs = now;
                // Update only lastUpdateCheckMs atomically so UI edits aren't overwritten!
                WatchlistStore.updateLastUpdateCheckMs(appCtx, now);

                boolean hasNew = compareVersions(info.cleanVersion, BuildConfig.VERSION_NAME) > 0;
                MAIN.post(() -> {
                    if (!isActivityAlive(activity)) return;
                    if (hasNew) {
                        showUpdateAvailableDialog(activity, config, info);
                    } else if (manual) {
                        MaterialAlertDialogBuilder b = new MaterialAlertDialogBuilder(activity)
                                .setTitle("已是最新版本")
                                .setMessage("当前版本：v" + BuildConfig.VERSION_NAME
                                        + "\nGitHub 最新版本：" + info.tagName
                                        + "\n更新源：" + repo
                                        + (token.isEmpty() ? "" : "\n模式：私密仓库自动更新已就绪"))
                                .setPositiveButton("知道了", null)
                                .setNeutralButton("更新设置", (d, w) -> showRepoSettingsDialog(activity, config, false));
                        b.setNegativeButton("复制口令给朋友", (d, w) -> copyShareInvite(activity, config));
                        b.show();
                    }
                });
            } catch (Exception e) {
                if (manual) {
                    String errMsg = e.getMessage() != null ? e.getMessage() : "网络连接失败";
                    boolean looksPrivateNoToken = token.isEmpty() && errMsg.contains("HTTP 404");
                    MAIN.post(() -> {
                        if (!isActivityAlive(activity)) return;
                        if (looksPrivateNoToken) {
                            showPrivateInvitePrompt(activity, config);
                            return;
                        }
                        new MaterialAlertDialogBuilder(activity)
                                .setTitle("检查更新失败")
                                .setMessage(errMsg + "\n\n当前更新源：" + repo + "\n提示：请确认网络可访问 GitHub，且更新密钥未过期。")
                                .setPositiveButton("修改更新源", (d, w) -> showRepoSettingsDialog(activity, config, true))
                                .setNegativeButton("关闭", null)
                                .show();
                    });
                }
            }
        });
    }

    private static ReleaseInfo fetchLatestRelease(String repo, String token) throws Exception {
        String apiUrl = "https://api.github.com/repos/" + repo + "/releases/latest";
        Request.Builder rb = new Request.Builder()
                .url(apiUrl)
                .header("Accept", "application/vnd.github+json")
                .header("User-Agent", "JableTracker-Android/" + BuildConfig.VERSION_NAME);
        if (!token.isEmpty()) {
            rb.header("Authorization", "Bearer " + token);
        }

        try (Response resp = HTTP.newCall(rb.build()).execute()) {
            int code = resp.code();
            if (code == 404) {
                throw new Exception("未找到该仓库的 Release（HTTP 404），请确认仓库名正确或私密仓库已填写只读更新密钥。");
            }
            if (code == 401 || code == 403) {
                throw new Exception("更新密钥无效或已过期（HTTP " + code + "），请重新填写有效的只读 Token。");
            }
            if (!resp.isSuccessful() || resp.body() == null) {
                throw new Exception("GitHub 返回异常状态码：HTTP " + code);
            }

            JSONObject obj = new JSONObject(resp.body().string());
            ReleaseInfo info = new ReleaseInfo();
            info.tagName = obj.optString("tag_name", "").trim();
            info.cleanVersion = stripVersionPrefix(info.tagName);
            info.title = obj.optString("name", info.tagName).trim();
            info.body = obj.optString("body", "").trim();
            info.htmlUrl = obj.optString("html_url", "https://github.com/" + repo + "/releases");

            // Prefer matching JableTracker-v*.apk; fallback to any .apk asset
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
                    info.apkApiUrl = chosen.optString("url", "");
                    info.apkSize = chosen.optLong("size", 0L);
                }
            }
            if (info.cleanVersion.isEmpty()) {
                throw new Exception("无法解析版本号（tag_name 为空）");
            }
            return info;
        }
    }

    private static void showUpdateAvailableDialog(AppCompatActivity activity, Models.PushConfig config, ReleaseInfo info) {
        if (!isActivityAlive(activity)) return;
        String sizeStr = info.apkSize > 0
                ? String.format(Locale.US, "（约 %.1f MB）", info.apkSize / (1024.0 * 1024.0))
                : "";
        String notes = (info.body != null && !info.body.isEmpty())
                ? info.body
                : "包含最新功能优化与问题修复。";

        String msg = "当前版本：v" + BuildConfig.VERSION_NAME
                + "\n最新版本：" + info.tagName + sizeStr
                + "\n\n更新内容：\n" + notes;

        MaterialAlertDialogBuilder b = new MaterialAlertDialogBuilder(activity)
                .setTitle("发现新版本 " + info.tagName)
                .setMessage(msg)
                .setNegativeButton("稍后再说", null);

        if (info.apkDownloadUrl != null && !info.apkDownloadUrl.isEmpty()) {
            b.setPositiveButton("立即下载更新", (d, w) -> startDownloadAndInstall(activity, config, info));
            if (config == null || config.githubToken == null || config.githubToken.trim().isEmpty()) {
                b.setNeutralButton("浏览器下载", (d, w) -> BrowserLauncher.openUrl(activity, info.apkDownloadUrl, config));
            }
        } else {
            b.setPositiveButton("前往 GitHub 查看", (d, w) -> BrowserLauncher.openUrl(activity, info.htmlUrl, config));
        }
        b.show();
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

        // Cancel & dismiss cleanly if Activity is destroyed mid-download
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

        final String token = config != null && config.githubToken != null ? config.githubToken.trim() : "";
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

                boolean usePrivateApi = !token.isEmpty() && info.apkApiUrl != null && !info.apkApiUrl.isEmpty();
                String dlUrl = usePrivateApi ? info.apkApiUrl : info.apkDownloadUrl;
                Request.Builder rb = new Request.Builder()
                        .url(dlUrl)
                        .header("User-Agent", "JableTracker-Android/" + BuildConfig.VERSION_NAME);
                if (usePrivateApi) {
                    rb.header("Accept", "application/octet-stream");
                    rb.header("Authorization", "Bearer " + token);
                }

                Call call = HTTP.newCall(rb.build());
                activeCall[0] = call;

                try (Response resp = call.execute()) {
                    if (!resp.isSuccessful() || resp.body() == null) {
                        throw new Exception("下载失败（HTTP " + resp.code() + "）");
                    }
                    ResponseBody body = resp.body();
                    long total = body.contentLength() > 0 ? body.contentLength() : info.apkSize;

                    try (InputStream in = body.byteStream();
                         FileOutputStream fos = new FileOutputStream(outFile)) {
                        byte[] buf = new byte[16384];
                        long readTotal = 0;
                        long lastUi = 0;
                        int n;
                        while ((n = in.read(buf)) != -1) {
                            if (cancelled.get()) {
                                throw new Exception("已取消下载");
                            }
                            fos.write(buf, 0, n);
                            readTotal += n;

                            long now = System.currentTimeMillis();
                            if (now - lastUi >= 120) {
                                lastUi = now;
                                long curBytes = readTotal;
                                long totBytes = total;
                                MAIN.post(() -> {
                                    if (!isActivityAlive(activity) || !dlg.isShowing()) return;
                                    if (totBytes > 0) {
                                        int pct = (int) Math.min(100, (curBytes * 100L) / totBytes);
                                        pb.setIndeterminate(false);
                                        pb.setProgress(pct);
                                        tvProgress.setText(String.format(Locale.US,
                                                "已下载 %d%%（%.2f MB / %.2f MB）",
                                                pct,
                                                curBytes / (1024.0 * 1024.0),
                                                totBytes / (1024.0 * 1024.0)));
                                    } else {
                                        tvProgress.setText(String.format(Locale.US,
                                                "已下载 %.2f MB...",
                                                curBytes / (1024.0 * 1024.0)));
                                    }
                                });
                            }
                        }
                        fos.flush();
                    }
                }

                // Verify downloaded APK integrity (size > 0 & ZIP magic 'PK')
                if (!isValidApkFile(outFile)) {
                    throw new Exception("安装包校验失败（文件损坏或非有效 APK），请重试");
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
                                    + "\n\n请确认网络可正常访问 GitHub 后重试。")
                            .setPositiveButton("重试", (d, w) -> startDownloadAndInstall(activity, config, info))
                            .setNegativeButton("关闭", null)
                            .show();
                });
            }
        });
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
        if (!isValidApkFile(apkFile)) {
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
     * SemVer-aware version comparison: 1.6.0-beta1 < 1.6.0, 1.6.0-beta1 < 1.6.0-rc1.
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

        // Equal numeric core: release (no pre-release) > pre-release
        if (pre1.isEmpty() && pre2.isEmpty()) return 0;
        if (pre1.isEmpty()) return 1;
        if (pre2.isEmpty()) return -1;
        return pre1.compareTo(pre2);
    }

    private static int parseIntSafe(String s) {
        try {
            String digits = s.replaceAll("[^0-9]", "");
            return digits.isEmpty() ? 0 : Integer.parseInt(digits);
        } catch (Exception e) {
            return 0;
        }
    }

    private static int dp(Context ctx, int value) {
        return Math.round(value * ctx.getResources().getDisplayMetrics().density);
    }
}
