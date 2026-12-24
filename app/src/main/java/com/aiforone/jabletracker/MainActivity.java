package com.aiforone.jabletracker;

import android.Manifest;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.provider.Settings;
import android.text.Editable;
import android.text.TextWatcher;
import android.view.LayoutInflater;
import android.view.View;
import android.widget.ArrayAdapter;
import android.widget.ProgressBar;
import android.widget.Spinner;
import android.widget.TextView;
import android.widget.Toast;

import androidx.activity.EdgeToEdge;
import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import androidx.appcompat.app.AppCompatActivity;
import androidx.appcompat.app.AppCompatDelegate;
import androidx.core.content.ContextCompat;
import androidx.core.graphics.Insets;
import androidx.core.view.ViewCompat;
import androidx.core.view.WindowInsetsCompat;
import androidx.recyclerview.widget.LinearLayoutManager;
import androidx.recyclerview.widget.RecyclerView;
import androidx.swiperefreshlayout.widget.SwipeRefreshLayout;

import com.google.android.material.appbar.MaterialToolbar;
import com.google.android.material.chip.Chip;
import com.google.android.material.dialog.MaterialAlertDialogBuilder;
import com.google.android.material.materialswitch.MaterialSwitch;
import com.google.android.material.tabs.TabLayout;
import com.google.android.material.textfield.TextInputEditText;

import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public class MainActivity extends AppCompatActivity {

    private WatchlistStore.WatchlistState watchlist;
    private Models.PushConfig config;
    private List<Models.VideoItem> top20Items = new ArrayList<>();
    private List<Models.VideoItem> rookieItems = new ArrayList<>();
    private List<Models.VideoItem> allItems = new ArrayList<>();
    private int activeModule = 0; // 0 = 顶级施法材料, 1 = 强力新晋法师
    private boolean rookieLoaded = false;
    private VideoAdapter adapter;

    private TabLayout tabModules;
    private TextInputEditText etFilter;
    private Chip chipOnlyJable, chipOnlyNew, chipUpcoming, chipRefresh, chipPush;
    private ProgressBar progressBar;
    private TextView tvStatus;
    private SwipeRefreshLayout swipeRefresh;

    private boolean isRunning = false;
    private final ExecutorService bgExec = Executors.newSingleThreadExecutor();

    private final ActivityResultLauncher<Intent> manageLauncher =
            registerForActivityResult(new ActivityResultContracts.StartActivityForResult(), result -> {
                if (result.getResultCode() == RESULT_OK) {
                    watchlist = WatchlistStore.load(this);
                    if (activeModule == 0) {
                        tvStatus.setText("名单已更新：当前追踪 " + watchlist.actresses.size() + " 位女优，正在重新扫描...");
                        startScan();
                    } else {
                        tvStatus.setText("名单已更新（" + watchlist.actresses.size() + " 位女优），切回「顶级施法材料」后可刷新");
                    }
                }
            });

    private final ActivityResultLauncher<String> notifPermLauncher =
            registerForActivityResult(new ActivityResultContracts.RequestPermission(), granted -> {
                if (!granted) {
                    Toast.makeText(this, "未开启通知权限，后台定时发现新片时将无法弹通知", Toast.LENGTH_LONG).show();
                }
            });

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        AppCompatDelegate.setDefaultNightMode(AppCompatDelegate.MODE_NIGHT_FOLLOW_SYSTEM);
        EdgeToEdge.enable(this);
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_main);

        View root = findViewById(R.id.rootContainer);
        ViewCompat.setOnApplyWindowInsetsListener(root, (v, windowInsets) -> {
            Insets bars = windowInsets.getInsets(WindowInsetsCompat.Type.systemBars() | WindowInsetsCompat.Type.displayCutout());
            v.setPadding(bars.left, bars.top, bars.right, bars.bottom);
            return WindowInsetsCompat.CONSUMED;
        });

        watchlist = WatchlistStore.load(this);
        config = WatchlistStore.loadConfig(this);

        MaterialToolbar toolbar = findViewById(R.id.toolbar);
        toolbar.setOnMenuItemClickListener(item -> {
            int id = item.getItemId();
            if (id == R.id.action_manage_list) {
                openManageActresses();
                return true;
            } else if (id == R.id.action_mark_all_seen) {
                confirmMarkAllSeen();
                return true;
            } else if (id == R.id.action_push_settings) {
                showPushAndScheduleDialog();
                return true;
            } else if (id == R.id.action_browser_settings) {
                BrowserLauncher.showBrowserPreferenceDialog(this, config);
                return true;
            } else if (id == R.id.action_check_update) {
                AppUpdater.checkForUpdate(this, config, true);
                return true;
            }
            return false;
        });

        tabModules = findViewById(R.id.tabModules);
        tabModules.addTab(tabModules.newTab().setText("顶级施法材料"));
        tabModules.addTab(tabModules.newTab().setText("强力新晋法师"));
        tabModules.addOnTabSelectedListener(new TabLayout.OnTabSelectedListener() {
            @Override
            public void onTabSelected(TabLayout.Tab tab) {
                int target = tab.getPosition();
                if (target == activeModule) return;
                if (isRunning) {
                    Toast.makeText(MainActivity.this, "正在扫描中，请稍候完成后再切换模块", Toast.LENGTH_SHORT).show();
                    TabLayout.Tab prev = tabModules.getTabAt(activeModule);
                    if (prev != null) prev.select();
                    return;
                }
                activeModule = target;
                allItems = (activeModule == 1) ? rookieItems : top20Items;
                refreshFilteredList();
                if (activeModule == 1 && !rookieLoaded) {
                    startScan();
                } else {
                    String modLabel = activeModule == 1 ? "强力新晋法师" : "顶级施法材料";
                    tvStatus.setText("已切换至「" + modLabel + "」：当前已加载 " + allItems.size() + " 部作品");
                }
            }

            @Override public void onTabUnselected(TabLayout.Tab tab) {}
            @Override public void onTabReselected(TabLayout.Tab tab) {}
        });

        etFilter = findViewById(R.id.etFilter);
        chipOnlyJable = findViewById(R.id.chipOnlyJable);
        chipOnlyNew = findViewById(R.id.chipOnlyNew);
        chipUpcoming = findViewById(R.id.chipUpcoming);
        chipRefresh = findViewById(R.id.chipRefresh);
        chipPush = findViewById(R.id.chipPush);
        progressBar = findViewById(R.id.progressBar);
        tvStatus = findViewById(R.id.tvStatus);
        swipeRefresh = findViewById(R.id.swipeRefresh);

        chipOnlyJable.setChecked(config.onlyJableIndexed);
        chipUpcoming.setChecked(config.includeUpcoming);
        chipOnlyJable.setOnCheckedChangeListener((b, c) -> {
            config.onlyJableIndexed = c;
            WatchlistStore.saveConfig(this, config);
            refreshFilteredList();
            if (!c && !isRunning) {
                localizeUnlocalizedItemsAsync();
            }
        });
        chipOnlyNew.setOnCheckedChangeListener((b, c) -> refreshFilteredList());
        chipUpcoming.setOnCheckedChangeListener((b, c) -> {
            config.includeUpcoming = c;
            WatchlistStore.saveConfig(this, config);
        });
        chipRefresh.setOnClickListener(v -> startScan());
        chipPush.setOnClickListener(v -> showPushAndScheduleDialog());

        etFilter.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) { refreshFilteredList(); }
            @Override public void afterTextChanged(Editable s) {}
        });

        RecyclerView rv = findViewById(R.id.recyclerVideos);
        rv.setLayoutManager(new LinearLayoutManager(this));
        adapter = new VideoAdapter(new VideoAdapter.Listener() {
            @Override
            public void onWatchJable(Models.VideoItem item) {
                if (!item.jableVerified) {
                    Toast.makeText(MainActivity.this, "该番号暂未在 Jable 索引中确认，尝试打开默认地址", Toast.LENGTH_SHORT).show();
                }
                BrowserLauncher.openInDefaultBrowser(MainActivity.this, item.getJableUrl());
            }

            @Override
            public void onOpenDetail(Models.VideoItem item) {
                openUrl(item.detailUrl);
            }

            @Override
            public void onCopyCode(Models.VideoItem item) {
                ClipboardManager cm = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
                if (cm != null) {
                    cm.setPrimaryClip(ClipData.newPlainText("code", item.code));
                    Toast.makeText(MainActivity.this, "已复制番号：" + item.code, Toast.LENGTH_SHORT).show();
                }
            }

            @Override
            public void onMarkSeen(Models.VideoItem item) {
                watchlist.seenCodes.add(item.code.toUpperCase(Locale.US));
                WatchlistStore.save(MainActivity.this, watchlist);
                item.isNew = false;
                refreshFilteredList();
                Toast.makeText(MainActivity.this, "已标记为已看：" + item.code, Toast.LENGTH_SHORT).show();
            }
        });
        rv.setAdapter(adapter);

        swipeRefresh.setOnRefreshListener(this::startScan);

        tvStatus.setText("已加载 " + watchlist.actresses.size() + " 位关注女优，已去重 " + watchlist.seenCodes.size() + " 个历史番号，正在自动检查...");
        startScan();
        AppUpdater.checkOnLaunchIfNeeded(this, config);
    }

    @Override
    protected void onResume() {
        super.onResume();
        AppUpdater.resumePendingInstallIfAny(this);
    }

    private void openManageActresses() {
        if (isRunning) {
            Toast.makeText(this, "正在扫描中，请稍候完成后再编辑名单", Toast.LENGTH_SHORT).show();
            return;
        }
        manageLauncher.launch(new Intent(this, ManageActressesActivity.class));
    }

    private void openUrl(String url) {
        BrowserLauncher.openUrl(this, url, config);
    }

    private void startScan() {
        if (isRunning) return;
        isRunning = true;
        final boolean isRookieMode = (activeModule == 1);
        final String modLabel = isRookieMode ? "强力新晋法师" : "顶级施法材料";
        watchlist = WatchlistStore.load(this);
        config = WatchlistStore.loadConfig(this);
        config.includeUpcoming = chipUpcoming.isChecked();
        config.onlyJableIndexed = chipOnlyJable.isChecked();

        int total = isRookieMode ? 10 : Math.max(1, watchlist.actresses.size());
        progressBar.setVisibility(View.VISIBLE);
        progressBar.setMax(total);
        progressBar.setProgress(0);
        swipeRefresh.setRefreshing(true);
        tvStatus.setText(isRookieMode
                ? "正在检索近半年潜力新人与重点新秀（FANZA 出道榜 + DMM 新人）..."
                : "正在并发检索 " + watchlist.actresses.size() + " 位女优新片（DMM + AV-Wiki）...");

        bgExec.execute(() -> {
            List<String> errs = new ArrayList<>();
            VideoFetcher.StageProgressCallback cb = (stage, done, tot, detail) -> runOnUiThread(() -> {
                progressBar.setMax(Math.max(1, tot));
                progressBar.setProgress(done);
                if ("fetch".equals(stage)) {
                    tvStatus.setText("[" + modLabel + "] 1/3 检索新片 " + done + "/" + tot + "：" + detail);
                } else if ("verify".equals(stage)) {
                    tvStatus.setText("[" + modLabel + "] 2/3 核验 Jable 收录 " + done + "/" + tot + "：" + detail);
                } else if ("localize".equals(stage)) {
                    tvStatus.setText("[" + modLabel + "] 3/3 自动中文化 " + done + "/" + tot + "：" + detail);
                }
            });
            List<Models.VideoItem> fetched = isRookieMode
                    ? VideoFetcher.fetchRookiesAndEnrich(getApplicationContext(), watchlist, config, cb, errs)
                    : VideoFetcher.fetchAndEnrich(getApplicationContext(), watchlist, config, cb, errs);

            runOnUiThread(() -> {
                isRunning = false;
                progressBar.setVisibility(View.GONE);
                swipeRefresh.setRefreshing(false);
                if (isRookieMode) {
                    rookieItems = fetched;
                    rookieLoaded = true;
                } else {
                    top20Items = fetched;
                }
                allItems = fetched;
                refreshFilteredList();

                int jableCount = 0;
                int jableNewCount = 0;
                int totalNewCount = 0;
                for (Models.VideoItem it : allItems) {
                    if (it.isNew) totalNewCount++;
                    if (it.jableVerified) {
                        jableCount++;
                        if (it.isNew) jableNewCount++;
                    }
                }
                int unverifiedCount = allItems.size() - jableCount;
                String msg = "[" + modLabel + "] 扫描完成：Jable 已收录 " + jableCount + " 部（未看新片 " + jableNewCount + " 部）";
                if (unverifiedCount > 0) {
                    msg += chipOnlyJable.isChecked()
                            ? "，已过滤未收录 " + unverifiedCount + " 部"
                            : "，另有未收录 " + unverifiedCount + " 部（总未看 " + totalNewCount + " 部）";
                }
                if (allItems.isEmpty() && !errs.isEmpty()) {
                    msg += "（网络受限，请确认手机已开启可访问 DMM 的代理/VPN）";
                }
                tvStatus.setText(msg);
            });
        });
    }

    private void localizeUnlocalizedItemsAsync() {
        List<Models.VideoItem> pending = new ArrayList<>();
        for (Models.VideoItem it : allItems) {
            if (it != null && (it.translatedTitle == null || it.translatedTitle.isEmpty())) {
                pending.add(it);
            }
        }
        if (pending.isEmpty()) return;
        bgExec.execute(() -> {
            TextLocalizer.localizeBatch(getApplicationContext(), pending, null);
            runOnUiThread(this::refreshFilteredList);
        });
    }

    private void refreshFilteredList() {
        String kw = etFilter.getText() != null ? etFilter.getText().toString().trim().toLowerCase(Locale.US) : "";
        boolean onlyJable = chipOnlyJable.isChecked();
        boolean onlyNew = chipOnlyNew.isChecked();
        List<Models.VideoItem> filtered = new ArrayList<>();
        for (Models.VideoItem it : allItems) {
            if (onlyJable && !it.jableVerified) continue;
            if (onlyNew && !it.isNew) continue;
            if (!kw.isEmpty()) {
                boolean match = containsIgnoreCase(it.actressName, kw)
                        || containsIgnoreCase(it.code, kw)
                        || containsIgnoreCase(it.title, kw)
                        || containsIgnoreCase(it.translatedTitle, kw)
                        || containsIgnoreCase(it.jableTitle, kw)
                        || containsIgnoreCase(it.summary, kw)
                        || containsIgnoreCase(it.translatedSummary, kw);
                if (!match) continue;
            }
            filtered.add(it);
        }
        adapter.setItems(filtered);
    }

    private static boolean containsIgnoreCase(String s, String kwLower) {
        return s != null && !s.isEmpty() && s.toLowerCase(Locale.US).contains(kwLower);
    }

    private void confirmMarkAllSeen() {
        boolean onlyJable = chipOnlyJable.isChecked();
        List<Models.VideoItem> targets = new ArrayList<>();
        for (Models.VideoItem it : allItems) {
            if (onlyJable && !it.jableVerified) continue;
            if (it.isNew) targets.add(it);
        }
        if (targets.isEmpty()) {
            Toast.makeText(this, "当前没有待标记的新片", Toast.LENGTH_SHORT).show();
            return;
        }
        int finalNew = targets.size();
        new MaterialAlertDialogBuilder(this)
                .setTitle("全部标记为已看？")
                .setMessage("将把当前列表中的 " + finalNew + " 部新片加入去重列表，下次刷新不再提示。")
                .setPositiveButton("确定标记", (d, w) -> {
                    for (Models.VideoItem it : targets) {
                        watchlist.seenCodes.add(it.code.toUpperCase(Locale.US));
                        it.isNew = false;
                    }
                    WatchlistStore.save(this, watchlist);
                    refreshFilteredList();
                    Toast.makeText(this, "已将 " + finalNew + " 部新片记入已看列表", Toast.LENGTH_SHORT).show();
                })
                .setNegativeButton("取消", null)
                .show();
    }

    private void showPushAndScheduleDialog() {
        View v = LayoutInflater.from(this).inflate(R.layout.dialog_push_settings, null);
        MaterialSwitch swDaily = v.findViewById(R.id.swDailySchedule);
        View btnBattery = v.findViewById(R.id.btnBatterySettings);
        Spinner spChannel = v.findViewById(R.id.spChannel);
        TextInputEditText etToken = v.findViewById(R.id.etToken);

        swDaily.setChecked(config.dailyScheduleEnabled);
        btnBattery.setOnClickListener(btn -> {
            try {
                startActivity(new Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS));
            } catch (Exception e) {
                try {
                    Intent i = new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                            Uri.parse("package:" + getPackageName()));
                    startActivity(i);
                } catch (Exception ignored) {
                }
            }
        });

        String[] labels = new String[]{
                "不启用 (none)",
                "PushPlus 推送加 (pushplus)",
                "Server酱 (serverchan)",
                "企业微信群机器人 Webhook (wecom)"
        };
        ArrayAdapter<String> spAdapter = new ArrayAdapter<>(this, android.R.layout.simple_spinner_dropdown_item, labels);
        spChannel.setAdapter(spAdapter);
        spChannel.setSelection("pushplus".equals(config.channel) ? 1
                : "serverchan".equals(config.channel) ? 2
                : "wecom".equals(config.channel) ? 3 : 0);
        etToken.setText(config.tokenOrUrl);

        new MaterialAlertDialogBuilder(this)
                .setTitle("微信推送与每日定时设置")
                .setView(v)
                .setPositiveButton("保存设置", (d, w) -> {
                    applyPushDialog(swDaily, spChannel, etToken);
                    Toast.makeText(this, "设置已保存", Toast.LENGTH_SHORT).show();
                })
                .setNeutralButton("保存并立即推送", (d, w) -> {
                    applyPushDialog(swDaily, spChannel, etToken);
                    pushNow();
                })
                .setNegativeButton("取消", null)
                .show();
    }

    private void applyPushDialog(MaterialSwitch swDaily, Spinner spChannel, TextInputEditText etToken) {
        int pos = spChannel.getSelectedItemPosition();
        config.channel = pos == 1 ? "pushplus" : pos == 2 ? "serverchan" : pos == 3 ? "wecom" : "none";
        config.tokenOrUrl = etToken.getText() != null ? etToken.getText().toString().trim() : "";
        config.dailyScheduleEnabled = swDaily.isChecked();
        WatchlistStore.saveConfig(this, config);

        if (config.dailyScheduleEnabled && Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            if (ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS)
                    != PackageManager.PERMISSION_GRANTED) {
                notifPermLauncher.launch(Manifest.permission.POST_NOTIFICATIONS);
            }
        }
        DailyCheckWorker.updateSchedule(this, config.dailyScheduleEnabled);
    }

    private void pushNow() {
        boolean onlyJable = chipOnlyJable.isChecked();
        List<Models.VideoItem> toSend = new ArrayList<>();
        for (Models.VideoItem it : allItems) {
            if (onlyJable && !it.jableVerified) continue;
            if (it.isNew) toSend.add(it);
        }
        if (toSend.isEmpty()) {
            for (Models.VideoItem it : allItems) {
                if (onlyJable && !it.jableVerified) continue;
                toSend.add(it);
                if (toSend.size() >= 5) break;
            }
        }
        if (toSend.isEmpty()) {
            Toast.makeText(this, "请先刷新抓取新片后再推送", Toast.LENGTH_SHORT).show();
            return;
        }
        Toast.makeText(this, "正在发送微信推送...", Toast.LENGTH_SHORT).show();
        bgExec.execute(() -> {
            try {
                String res = WeChatPusher.push(config, toSend);
                runOnUiThread(() -> new MaterialAlertDialogBuilder(this)
                        .setTitle("推送结果")
                        .setMessage(res)
                        .setPositiveButton("知道了", null)
                        .show());
            } catch (Exception e) {
                runOnUiThread(() -> Toast.makeText(this, "推送失败：" + e.getMessage(), Toast.LENGTH_LONG).show());
            }
        });
    }
}
