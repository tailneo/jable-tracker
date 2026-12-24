package com.aiforone.jabletracker;

import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.graphics.drawable.Drawable;
import android.net.Uri;
import android.os.Build;
import android.text.TextUtils;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ArrayAdapter;
import android.widget.CheckBox;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ListView;
import android.widget.TextView;
import android.widget.Toast;

import androidx.annotation.NonNull;
import androidx.annotation.Nullable;
import androidx.appcompat.app.AlertDialog;
import androidx.core.content.ContextCompat;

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
        public final Drawable icon;
        public final boolean isSystemChooser;

        public BrowserEntry(String packageName, String activityName, String label, Drawable icon, boolean isSystemChooser) {
            this.packageName = packageName;
            this.activityName = activityName;
            this.label = label;
            this.icon = icon;
            this.isSystemChooser = isSystemChooser;
        }
    }

    /**
     * Directly invoke Android's default browser via Intent.ACTION_VIEW without showing
     * any intermediate in-app browser picker dialog.
     */
    public static void openInDefaultBrowser(Context ctx, String url) {
        if (url == null || url.trim().isEmpty()) return;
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
     * Open a URL in an external browser app (never embedded inside this app).
     * If a remembered browser is configured and still installed, launch it directly;
     * otherwise directly invoke the phone's default browser via Intent.ACTION_VIEW.
     */
    public static void openUrl(Context ctx, String url, Models.PushConfig config) {
        if (url == null || url.trim().isEmpty()) return;
        String cleanUrl = url.trim();

        if (config != null && config.preferredBrowserPkg != null && !config.preferredBrowserPkg.trim().isEmpty()) {
            String prefPkg = config.preferredBrowserPkg.trim();
            String prefAct = config.preferredBrowserActivity != null ? config.preferredBrowserActivity.trim() : "";
            if (launchExternalBrowser(ctx, cleanUrl, prefPkg, prefAct)) {
                return;
            }
            // Remembered browser was uninstalled or unavailable; clear it and fall back to default browser.
            config.preferredBrowserPkg = "";
            config.preferredBrowserActivity = "";
            WatchlistStore.saveConfig(ctx, config);
        }

        openInDefaultBrowser(ctx, cleanUrl);
    }

    /**
     * Show a dialog to configure the preferred browser (or reset to "ask every time").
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

    public static void showBrowserPickerDialog(Context ctx, String url, Models.PushConfig config, boolean forceChooser) {
        List<BrowserEntry> browsers = queryInstalledBrowsers(ctx);
        if (browsers.isEmpty() || forceChooser) {
            launchSystemChooser(ctx, url);
            return;
        }

        List<BrowserEntry> entries = new ArrayList<>(browsers);
        entries.add(new BrowserEntry(
                "",
                "",
                "使用系统更多应用选择框...",
                ContextCompat.getDrawable(ctx, android.R.drawable.ic_menu_share),
                true
        ));

        int dp12 = dp(ctx, 12);
        int dp16 = dp(ctx, 16);
        int dp8 = dp(ctx, 8);
        int dp36 = dp(ctx, 36);

        LinearLayout container = new LinearLayout(ctx);
        container.setOrientation(LinearLayout.VERTICAL);
        container.setPadding(dp16, dp8, dp16, 0);

        TextView tvUrl = new TextView(ctx);
        tvUrl.setText(url);
        tvUrl.setSingleLine(true);
        tvUrl.setEllipsize(TextUtils.TruncateAt.MIDDLE);
        tvUrl.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12);
        tvUrl.setTextColor(ContextCompat.getColor(ctx, R.color.text_secondary));
        tvUrl.setPadding(0, 0, 0, dp8);
        container.addView(tvUrl);

        ListView listView = new ListView(ctx);
        listView.setDividerHeight(1);
        int lvHeight = entries.size() > 5 ? dp(ctx, 300) : ViewGroup.LayoutParams.WRAP_CONTENT;
        LinearLayout.LayoutParams lvParams = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                lvHeight
        );
        listView.setLayoutParams(lvParams);

        ArrayAdapter<BrowserEntry> listAdapter = new ArrayAdapter<BrowserEntry>(ctx, 0, entries) {
            @NonNull
            @Override
            public View getView(int position, @Nullable View convertView, @NonNull ViewGroup parent) {
                LinearLayout row;
                ImageView ivIcon;
                TextView tvName;
                TextView tvPkg;

                if (convertView instanceof LinearLayout) {
                    row = (LinearLayout) convertView;
                    ivIcon = row.findViewWithTag("icon");
                    tvName = row.findViewWithTag("name");
                    tvPkg = row.findViewWithTag("pkg");
                } else {
                    row = new LinearLayout(ctx);
                    row.setOrientation(LinearLayout.HORIZONTAL);
                    row.setGravity(Gravity.CENTER_VERTICAL);
                    row.setPadding(dp8, dp12, dp8, dp12);

                    ivIcon = new ImageView(ctx);
                    ivIcon.setTag("icon");
                    LinearLayout.LayoutParams iconLp = new LinearLayout.LayoutParams(dp36, dp36);
                    iconLp.setMarginEnd(dp12);
                    ivIcon.setLayoutParams(iconLp);
                    ivIcon.setScaleType(ImageView.ScaleType.FIT_CENTER);
                    row.addView(ivIcon);

                    LinearLayout col = new LinearLayout(ctx);
                    col.setOrientation(LinearLayout.VERTICAL);
                    col.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

                    tvName = new TextView(ctx);
                    tvName.setTag("name");
                    tvName.setTextSize(TypedValue.COMPLEX_UNIT_SP, 15);
                    tvName.setTextColor(ContextCompat.getColor(ctx, R.color.text_primary));
                    col.addView(tvName);

                    tvPkg = new TextView(ctx);
                    tvPkg.setTag("pkg");
                    tvPkg.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11);
                    tvPkg.setTextColor(ContextCompat.getColor(ctx, R.color.text_secondary));
                    col.addView(tvPkg);

                    row.addView(col);
                }

                BrowserEntry item = getItem(position);
                if (item != null) {
                    if (item.icon != null) {
                        ivIcon.setImageDrawable(item.icon);
                    } else {
                        ivIcon.setImageResource(android.R.drawable.sym_def_app_icon);
                    }
                    tvName.setText(item.label);
                    if (item.isSystemChooser) {
                        tvPkg.setText("调用安卓系统自带的打开方式列表");
                    } else {
                        tvPkg.setText(item.packageName);
                    }
                }
                return row;
            }
        };
        listView.setAdapter(listAdapter);
        container.addView(listView);

        CheckBox cbRemember = new CheckBox(ctx);
        cbRemember.setText("记住选择，下次直接用该浏览器打开");
        cbRemember.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13);
        cbRemember.setTextColor(ContextCompat.getColor(ctx, R.color.text_secondary));
        cbRemember.setChecked(false);
        LinearLayout.LayoutParams cbLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
        );
        cbLp.topMargin = dp8;
        cbRemember.setLayoutParams(cbLp);
        container.addView(cbRemember);

        AlertDialog dialog = new MaterialAlertDialogBuilder(ctx)
                .setTitle("选择浏览器打开")
                .setView(container)
                .setNeutralButton("复制链接", (d, w) -> {
                    ClipboardManager cm = (ClipboardManager) ctx.getSystemService(Context.CLIPBOARD_SERVICE);
                    if (cm != null) {
                        cm.setPrimaryClip(ClipData.newPlainText("url", url));
                        Toast.makeText(ctx, "已复制链接到剪贴板", Toast.LENGTH_SHORT).show();
                    }
                })
                .setNegativeButton("取消", null)
                .create();

        listView.setOnItemClickListener((parent, view, position, id) -> {
            BrowserEntry picked = entries.get(position);
            dialog.dismiss();
            if (picked.isSystemChooser) {
                launchSystemChooser(ctx, url);
                return;
            }
            if (cbRemember.isChecked() && config != null) {
                config.preferredBrowserPkg = picked.packageName;
                config.preferredBrowserActivity = picked.activityName;
                WatchlistStore.saveConfig(ctx, config);
                Toast.makeText(ctx, "已记住「" + picked.label + "」（可在右上角菜单更改）", Toast.LENGTH_SHORT).show();
            }
            if (!launchExternalBrowser(ctx, url, picked.packageName, picked.activityName)) {
                Toast.makeText(ctx, "无法启动「" + picked.label + "」，正在改用系统选择框", Toast.LENGTH_SHORT).show();
                launchSystemChooser(ctx, url);
            }
        });

        dialog.show();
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
                // Prefer standard main browser activity over custom-tab or incognito aliases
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
            Drawable icon = null;
            try {
                icon = ri.loadIcon(pm);
            } catch (Exception ignored) {
            }
            result.add(new BrowserEntry(
                    ri.activityInfo.packageName,
                    ri.activityInfo.name,
                    label,
                    icon,
                    false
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

    private static void launchSystemChooser(Context ctx, String url) {
        try {
            Intent target = new Intent(Intent.ACTION_VIEW, Uri.parse(url));
            target.addCategory(Intent.CATEGORY_BROWSABLE);
            target.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            Intent chooser = Intent.createChooser(target, "选择浏览器打开");
            chooser.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            ctx.startActivity(chooser);
        } catch (Exception e) {
            Toast.makeText(ctx, "未找到可用的浏览器：" + e.getMessage(), Toast.LENGTH_LONG).show();
        }
    }

    private static int dp(Context ctx, int value) {
        return Math.round(value * ctx.getResources().getDisplayMetrics().density);
    }
}
