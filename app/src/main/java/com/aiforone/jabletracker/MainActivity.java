package com.aiforone.jabletracker;

import android.Manifest;
import android.app.Dialog;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.res.Configuration;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.provider.Settings;
import android.text.Editable;
import android.text.TextWatcher;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.LayoutInflater;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ArrayAdapter;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.Spinner;
import android.widget.TextView;
import android.widget.Toast;

import androidx.activity.EdgeToEdge;
import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import androidx.annotation.NonNull;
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
import com.google.android.material.bottomsheet.BottomSheetDialog;
import com.google.android.material.button.MaterialButton;
import com.google.android.material.chip.Chip;
import com.google.android.material.dialog.MaterialAlertDialogBuilder;
import com.google.android.material.materialswitch.MaterialSwitch;
import com.google.android.material.snackbar.Snackbar;
import com.google.android.material.tabs.TabLayout;
import com.google.android.material.textfield.TextInputEditText;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public class MainActivity extends AppCompatActivity {

    // Preserves scan results across theme switches / uiMode configuration changes without re-scanning
    private static final class ScanSessionCache {
        static List<Models.VideoItem> top20Items = null;
        static List<Models.VideoItem> rookieItems = null;
        static boolean rookieLoaded = false;
        static int activeModule = 0;
        static boolean watchlistDirtyForTop20 = false;
        static boolean top20ScannedWithUpcoming = true;
        static boolean rookieScannedWithUpcoming = true;
        static String lastStatusText = "";
    }

    private WatchlistStore.WatchlistState watchlist;
    private Models.PushConfig config;
    private List<Models.VideoItem> top20Items = new ArrayList<>();
    private List<Models.VideoItem> rookieItems = new ArrayList<>();
    private List<Models.VideoItem> allItems = new ArrayList<>();
    private int activeModule = 0; // 0 = 顶级施法材料, 1 = 强力新晋法师
    private boolean rookieLoaded = false;
    private boolean watchlistDirtyForTop20 = false;
    private boolean top20ScannedWithUpcoming = true;
    private boolean rookieScannedWithUpcoming = true;
    private int lastUiNightMode = Configuration.UI_MODE_NIGHT_UNDEFINED;
    private VideoAdapter adapter;

    private View rootContainer;
    private TabLayout tabModules;
    private TextInputEditText etFilter;
    private Chip chipOnlyJable, chipOnlyNew, chipOnlySub, chipOnlyFav, chipUpcoming, chipMaxAge, chipSort, chipRefresh, chipPush;
    private ProgressBar progressBar;
    private TextView tvStatus;
    private SwipeRefreshLayout swipeRefresh;
    private View emptyStateContainer;
    private TextView tvEmptyTitle, tvEmptyHint;

    private volatile boolean isRunning = false;
    private ExecutorService bgExec;

    private final ActivityResultLauncher<Intent> manageLauncher =
            registerForActivityResult(new ActivityResultContracts.StartActivityForResult(), result -> {
                if (result.getResultCode() == RESULT_OK) {
                    watchlist = WatchlistStore.load(this);
                    syncFlagsFromWatchlist();
                    if (activeModule == 0) {
                        watchlistDirtyForTop20 = false;
                        tvStatus.setText("名单已更新：当前追踪 " + watchlist.actresses.size() + " 位女优，正在重新扫描...");
                        startScan();
                    } else {
                        top20Items.clear();
                        watchlistDirtyForTop20 = true;
                        tvStatus.setText("名单已更新（" + watchlist.actresses.size() + " 位女优），切回「顶级施法材料」将自动刷新");
                    }
                }
            });

    private final ActivityResultLauncher<String> notifPermLauncher =
            registerForActivityResult(new ActivityResultContracts.RequestPermission(), granted -> {
                if (!granted && isAlive()) {
                    new MaterialAlertDialogBuilder(this)
                            .setTitle("未开启通知权限")
                            .setMessage("Android 13+ 需要授予通知权限，才能在后台定时发现新片时弹出系统提醒。是否前往系统设置开启？")
                            .setPositiveButton("前往开启", (d, w) -> openAppNotificationSettings())
                            .setNegativeButton("稍后再说", null)
                            .show();
                }
            });

    private final ActivityResultLauncher<String> exportDocLauncher =
            registerForActivityResult(new ActivityResultContracts.CreateDocument("application/json"), uri -> {
                if (uri == null) return;
                bgExec.execute(() -> {
                    try {
                        String json = WatchlistStore.exportWatchlistJson(watchlist);
                        try (OutputStream os = getContentResolver().openOutputStream(uri)) {
                            if (os == null) throw new Exception("无法写入目标文件");
                            os.write(json.getBytes(StandardCharsets.UTF_8));
                            os.flush();
                        }
                        runUi(() -> Toast.makeText(this,
                                "已导出 watchlist.json（" + watchlist.actresses.size() + " 位女优 / "
                                        + watchlist.seenCodes.size() + " 已看 / "
                                        + watchlist.favoriteCodes.size() + " 收藏）",
                                Toast.LENGTH_LONG).show());
                    } catch (Exception e) {
                        runUi(() -> Toast.makeText(this, "导出失败：" + e.getMessage(), Toast.LENGTH_LONG).show());
                    }
                });
            });

    private final ActivityResultLauncher<String[]> importDocLauncher =
            registerForActivityResult(new ActivityResultContracts.OpenDocument(), uri -> {
                if (uri == null) return;
                bgExec.execute(() -> {
                    try {
                        String json;
                        try (InputStream is = getContentResolver().openInputStream(uri)) {
                            if (is == null) throw new Exception("无法读取所选文件");
                            ByteArrayOutputStream baos = new ByteArrayOutputStream();
                            byte[] buf = new byte[4096];
                            int n;
                            while ((n = is.read(buf)) != -1) baos.write(buf, 0, n);
                            json = new String(baos.toByteArray(), StandardCharsets.UTF_8);
                        }
                        runUi(() -> promptImportMode(json));
                    } catch (Exception e) {
                        runUi(() -> Toast.makeText(this, "读取文件失败：" + e.getMessage(), Toast.LENGTH_LONG).show());
                    }
                });
            });

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        config = WatchlistStore.loadConfig(this);
        applyThemeMode(config.themeMode);
        EdgeToEdge.enable(this);
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_main);

        lastUiNightMode = getResources().getConfiguration().uiMode & Configuration.UI_MODE_NIGHT_MASK;
        bgExec = Executors.newSingleThreadExecutor();

        rootContainer = findViewById(R.id.rootContainer);
        View appBarContainer = findViewById(R.id.appBarContainer);
        RecyclerView rv = findViewById(R.id.recyclerVideos);
        final int baseRvBottom = rv.getPaddingBottom();

        ViewCompat.setOnApplyWindowInsetsListener(rootContainer, (v, windowInsets) -> {
            Insets bars = windowInsets.getInsets(WindowInsetsCompat.Type.systemBars() | WindowInsetsCompat.Type.displayCutout());
            v.setPadding(bars.left, 0, bars.right, 0);
            appBarContainer.setPadding(appBarContainer.getPaddingLeft(), bars.top,
                    appBarContainer.getPaddingRight(), appBarContainer.getPaddingBottom());
            rv.setPadding(rv.getPaddingLeft(), rv.getPaddingTop(),
                    rv.getPaddingRight(), baseRvBottom + bars.bottom);
            return WindowInsetsCompat.CONSUMED;
        });

        watchlist = WatchlistStore.load(this);

        MaterialToolbar toolbar = findViewById(R.id.toolbar);
        toolbar.setOnMenuItemClickListener(item -> {
            int id = item.getItemId();
            if (id == R.id.action_manage_list) {
                openManageActresses();
                return true;
            } else if (id == R.id.action_mark_all_seen) {
                confirmMarkAllSeen();
                return true;
            } else if (id == R.id.action_seen_history) {
                showSeenHistoryDialog();
                return true;
            } else if (id == R.id.action_search_cache) {
                showSearchAndCacheDialog();
                return true;
            } else if (id == R.id.action_push_settings) {
                showPushAndScheduleDialog();
                return true;
            } else if (id == R.id.action_export_import) {
                showExportImportDialog();
                return true;
            } else if (id == R.id.action_browser_settings) {
                BrowserLauncher.showBrowserPreferenceDialog(this, config);
                return true;
            } else if (id == R.id.action_theme_settings) {
                showThemeDialog();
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

        etFilter = findViewById(R.id.etFilter);
        chipOnlyJable = findViewById(R.id.chipOnlyJable);
        chipOnlyNew = findViewById(R.id.chipOnlyNew);
        chipOnlySub = findViewById(R.id.chipOnlySub);
        chipOnlyFav = findViewById(R.id.chipOnlyFav);
        chipUpcoming = findViewById(R.id.chipUpcoming);
        chipMaxAge = findViewById(R.id.chipMaxAge);
        chipSort = findViewById(R.id.chipSort);
        chipRefresh = findViewById(R.id.chipRefresh);
        chipPush = findViewById(R.id.chipPush);
        progressBar = findViewById(R.id.progressBar);
        tvStatus = findViewById(R.id.tvStatus);
        swipeRefresh = findViewById(R.id.swipeRefresh);
        emptyStateContainer = findViewById(R.id.emptyStateContainer);
        tvEmptyTitle = findViewById(R.id.tvEmptyTitle);
        tvEmptyHint = findViewById(R.id.tvEmptyHint);

        findViewById(R.id.btnEmptyClearFilter).setOnClickListener(v -> clearAllFilters());
        findViewById(R.id.btnEmptyRescan).setOnClickListener(v -> startScan());

        chipOnlyJable.setChecked(config.onlyJableIndexed);
        chipOnlySub.setChecked(config.onlyChineseSub);
        chipOnlyFav.setChecked(config.onlyFavorites);
        chipUpcoming.setChecked(config.includeUpcoming);
        updateMaxAgeChipLabel();
        updateSortChipLabel();

        chipOnlyJable.setOnCheckedChangeListener((b, c) -> {
            config.onlyJableIndexed = c;
            WatchlistStore.saveConfig(this, config);
            refreshFilteredList();
            if (!c && !isRunning) {
                localizeUnlocalizedItemsAsync();
            }
        });
        chipOnlyNew.setOnCheckedChangeListener((b, c) -> refreshFilteredList());
        chipOnlySub.setOnCheckedChangeListener((b, c) -> {
            config.onlyChineseSub = c;
            WatchlistStore.saveConfig(this, config);
            refreshFilteredList();
        });
        chipOnlyFav.setOnCheckedChangeListener((b, c) -> {
            config.onlyFavorites = c;
            WatchlistStore.saveConfig(this, config);
            refreshFilteredList();
        });
        chipUpcoming.setOnCheckedChangeListener((b, c) -> {
            config.includeUpcoming = c;
            WatchlistStore.saveConfig(this, config);
            refreshFilteredList();
            boolean scannedWithUp = (activeModule == 1) ? rookieScannedWithUpcoming : top20ScannedWithUpcoming;
            if (c && !scannedWithUp && !isRunning) {
                Toast.makeText(this, "已开启预约新作，正在刷新获取即将发售影片...", Toast.LENGTH_SHORT).show();
                startScan();
            }
        });
        chipMaxAge.setOnClickListener(v -> showMaxAgeDialog());
        chipSort.setOnClickListener(v -> showSortModeDialog());
        chipRefresh.setOnClickListener(v -> startScan());
        chipPush.setOnClickListener(v -> showPushAndScheduleDialog());

        etFilter.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) { refreshFilteredList(); }
            @Override public void afterTextChanged(Editable s) {}
        });

        rv.setLayoutManager(new LinearLayoutManager(this));
        adapter = new VideoAdapter(new VideoAdapter.Listener() {
            @Override
            public void onWatchJable(Models.VideoItem item) {
                Models.VideoItem live = findLiveItem(item);
                if (!live.jableVerified) {
                    Toast.makeText(MainActivity.this, "该番号暂未在 Jable 索引中确认，尝试打开默认地址", Toast.LENGTH_SHORT).show();
                }
                openUrl(live.getJableUrl());
            }

            @Override
            public void onOpenDetailSheet(Models.VideoItem item) {
                showVideoDetailSheet(findLiveItem(item));
            }

            @Override
            public void onPreviewCover(Models.VideoItem item) {
                showFullScreenCover(findLiveItem(item));
            }

            @Override
            public void onCopyCode(Models.VideoItem item) {
                copyCodeToClipboard(item.getSafeCode());
            }

            @Override
            public void onMarkSeen(Models.VideoItem item) {
                markItemSeenWithUndo(findLiveItem(item));
            }

            @Override
            public void onToggleFavorite(Models.VideoItem item) {
                toggleFavorite(findLiveItem(item));
            }

            @Override
            public void onFollowRookie(Models.VideoItem item) {
                followRookieActress(findLiveItem(item));
            }
        });
        rv.setAdapter(adapter);

        swipeRefresh.setOnRefreshListener(this::startScan);

        // Restore in-memory scan session if recreated (e.g. theme change) without re-scanning
        boolean restoredFromSession = false;
        if (ScanSessionCache.top20Items != null || ScanSessionCache.rookieItems != null) {
            if (ScanSessionCache.top20Items != null) top20Items = new ArrayList<>(ScanSessionCache.top20Items);
            if (ScanSessionCache.rookieItems != null) rookieItems = new ArrayList<>(ScanSessionCache.rookieItems);
            rookieLoaded = ScanSessionCache.rookieLoaded;
            activeModule = ScanSessionCache.activeModule;
            watchlistDirtyForTop20 = ScanSessionCache.watchlistDirtyForTop20;
            top20ScannedWithUpcoming = ScanSessionCache.top20ScannedWithUpcoming;
            rookieScannedWithUpcoming = ScanSessionCache.rookieScannedWithUpcoming;
            allItems = (activeModule == 1) ? rookieItems : top20Items;
            TabLayout.Tab sel = tabModules.getTabAt(activeModule);
            if (sel != null) sel.select();
            syncFlagsFromWatchlist();
            if (ScanSessionCache.lastStatusText != null && !ScanSessionCache.lastStatusText.isEmpty()) {
                tvStatus.setText(ScanSessionCache.lastStatusText);
            }
            refreshFilteredList();
            restoredFromSession = !allItems.isEmpty();
        }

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
                syncFlagsFromWatchlist();
                refreshFilteredList();
                if (activeModule == 1 && !rookieLoaded) {
                    startScan();
                } else if (activeModule == 0 && (watchlistDirtyForTop20 || top20Items.isEmpty())) {
                    watchlistDirtyForTop20 = false;
                    startScan();
                } else {
                    String modLabel = activeModule == 1 ? "强力新晋法师" : "顶级施法材料";
                    tvStatus.setText("已切换至「" + modLabel + "」：当前已加载 " + allItems.size() + " 部作品");
                }
            }

            @Override public void onTabUnselected(TabLayout.Tab tab) {}
            @Override public void onTabReselected(TabLayout.Tab tab) {}
        });

        if (!restoredFromSession) {
            tvStatus.setText("已加载 " + watchlist.actresses.size() + " 位关注女优，已去重 " + watchlist.seenCodes.size() + " 个历史番号，正在自动检查...");
            startScan();
        }
        AppUpdater.checkOnLaunchIfNeeded(this, config);
    }

    @Override
    public void onConfigurationChanged(@NonNull Configuration newConfig) {
        super.onConfigurationChanged(newConfig);
        int newNight = newConfig.uiMode & Configuration.UI_MODE_NIGHT_MASK;
        if (newNight != lastUiNightMode) {
            lastUiNightMode = newNight;
            saveSessionCache();
            recreate();
        }
    }

    @Override
    protected void onResume() {
        super.onResume();
        AppUpdater.resumePendingInstallIfAny(this);
    }

    @Override
    protected void onDestroy() {
        saveSessionCache();
        if (bgExec != null) {
            bgExec.shutdownNow();
        }
        super.onDestroy();
    }

    private void saveSessionCache() {
        ScanSessionCache.top20Items = new ArrayList<>(top20Items);
        ScanSessionCache.rookieItems = new ArrayList<>(rookieItems);
        ScanSessionCache.rookieLoaded = rookieLoaded;
        ScanSessionCache.activeModule = activeModule;
        ScanSessionCache.watchlistDirtyForTop20 = watchlistDirtyForTop20;
        ScanSessionCache.top20ScannedWithUpcoming = top20ScannedWithUpcoming;
        ScanSessionCache.rookieScannedWithUpcoming = rookieScannedWithUpcoming;
        ScanSessionCache.lastStatusText = tvStatus != null && tvStatus.getText() != null
                ? tvStatus.getText().toString() : "";
    }

    private boolean isAlive() {
        return !isFinishing() && !isDestroyed();
    }

    private void runUi(Runnable action) {
        runOnUiThread(() -> {
            if (isAlive()) action.run();
        });
    }

    private void applyThemeMode(String mode) {
        if ("light".equalsIgnoreCase(mode)) {
            AppCompatDelegate.setDefaultNightMode(AppCompatDelegate.MODE_NIGHT_NO);
        } else if ("dark".equalsIgnoreCase(mode)) {
            AppCompatDelegate.setDefaultNightMode(AppCompatDelegate.MODE_NIGHT_YES);
        } else {
            AppCompatDelegate.setDefaultNightMode(AppCompatDelegate.MODE_NIGHT_FOLLOW_SYSTEM);
        }
    }

    private Models.VideoItem findLiveItem(Models.VideoItem snapshot) {
        if (snapshot == null) return new Models.VideoItem();
        String code = snapshot.getSafeCode();
        if (!code.isEmpty()) {
            for (Models.VideoItem it : allItems) {
                if (it != null && code.equals(it.getSafeCode())) return it;
            }
        }
        return snapshot;
    }

    private void syncFlagsFromWatchlist() {
        syncListFlags(top20Items);
        syncListFlags(rookieItems);
    }

    private void syncListFlags(List<Models.VideoItem> list) {
        if (list == null || watchlist == null) return;
        for (Models.VideoItem it : list) {
            if (it == null) continue;
            String code = it.getSafeCode();
            if (!code.isEmpty()) {
                it.isNew = !watchlist.seenCodes.contains(code);
                it.isFavorite = watchlist.favoriteCodes.contains(code);
            }
        }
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

    private void copyCodeToClipboard(String code) {
        if (code == null || code.isEmpty()) return;
        ClipboardManager cm = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
        if (cm != null) {
            cm.setPrimaryClip(ClipData.newPlainText("code", code));
            Toast.makeText(this, "已复制番号：" + code, Toast.LENGTH_SHORT).show();
        }
    }

    private void markItemSeenWithUndo(Models.VideoItem item) {
        final String code = item.getSafeCode();
        if (code.isEmpty()) return;
        watchlist.seenCodes.add(code);
        WatchlistStore.saveAsync(this, watchlist);
        syncFlagsFromWatchlist();
        refreshFilteredList();

        Snackbar.make(rootContainer, "已标记为已看：" + code, Snackbar.LENGTH_LONG)
                .setAction("撤销", v -> {
                    watchlist.seenCodes.remove(code);
                    WatchlistStore.saveAsync(this, watchlist);
                    syncFlagsFromWatchlist();
                    refreshFilteredList();
                })
                .show();
    }

    private void toggleFavorite(Models.VideoItem item) {
        String code = item.getSafeCode();
        if (code.isEmpty()) return;
        boolean nowFav;
        if (watchlist.favoriteCodes.contains(code)) {
            watchlist.favoriteCodes.remove(code);
            nowFav = false;
        } else {
            watchlist.favoriteCodes.add(code);
            nowFav = true;
        }
        WatchlistStore.saveAsync(this, watchlist);
        syncFlagsFromWatchlist();
        refreshFilteredList();
        Toast.makeText(this, nowFav ? ("已收藏 ★ " + code) : ("已取消收藏：" + code), Toast.LENGTH_SHORT).show();
    }

    private void followRookieActress(Models.VideoItem item) {
        if (item == null) return;
        String name = item.actressName != null ? item.actressName.trim() : "";
        String jp = (item.actressJpName != null && !item.actressJpName.trim().isEmpty())
                ? item.actressJpName.trim() : name;
        if (name.isEmpty() || "潜力新人".equals(name)) {
            Toast.makeText(this, "该作品未识别到具体女优名", Toast.LENGTH_SHORT).show();
            return;
        }
        // Check duplicates
        for (Models.ActressInfo a : watchlist.actresses) {
            if (a == null) continue;
            if ((a.jpName != null && a.jpName.equalsIgnoreCase(jp))
                    || (a.name != null && a.name.equalsIgnoreCase(name))) {
                Toast.makeText(this, "「" + name + "」已在顶级施法材料名单中", Toast.LENGTH_SHORT).show();
                return;
            }
        }
        // Lookup offline Chinese name if available
        String displayName = name;
        List<ActressSuggester.Suggestion> local = ActressSuggester.searchLocal(jp, 1);
        if (!local.isEmpty() && local.get(0).jpName.equalsIgnoreCase(jp)) {
            displayName = local.get(0).cnName;
        }
        watchlist.actresses.add(new Models.ActressInfo(watchlist.actresses.size() + 1, displayName, jp, "-"));
        WatchlistStore.saveAsync(this, watchlist);
        top20Items.clear();
        watchlistDirtyForTop20 = true;

        Snackbar.make(rootContainer, "已将新人「" + displayName + "」加入顶级施法材料名单", Snackbar.LENGTH_LONG)
                .setAction("切回查看", v -> {
                    TabLayout.Tab t0 = tabModules.getTabAt(0);
                    if (t0 != null) t0.select();
                })
                .show();
    }

    private void clearAllFilters() {
        etFilter.setText("");
        chipOnlyJable.setChecked(false);
        chipOnlyNew.setChecked(false);
        chipOnlySub.setChecked(false);
        chipOnlyFav.setChecked(false);
        chipUpcoming.setChecked(true);
        config.maxAgeDays = 0;
        WatchlistStore.saveConfig(this, config);
        updateMaxAgeChipLabel();
        refreshFilteredList();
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
        final boolean scanIncludedUpcoming = config.includeUpcoming;

        int total = isRookieMode ? 10 : Math.max(1, watchlist.actresses.size());
        progressBar.setVisibility(View.VISIBLE);
        progressBar.setMax(total);
        progressBar.setProgress(0);
        swipeRefresh.setRefreshing(true);
        emptyStateContainer.setVisibility(View.GONE);
        tvStatus.setText(isRookieMode
                ? "正在并发检索近半年潜力新人（FANZA 出道榜 + DMM 新人）..."
                : "正在并发检索 " + watchlist.actresses.size() + " 位女优新片（DMM DVD + 配信 + AV-Wiki）...");

        bgExec.execute(() -> {
            List<String> errs = Collections.synchronizedList(new ArrayList<>());
            VideoFetcher.StageProgressCallback cb = (stage, done, tot, detail) -> runUi(() -> {
                progressBar.setMax(Math.max(1, tot));
                progressBar.setProgress(done);
                if ("fetch".equals(stage)) {
                    tvStatus.setText("[" + modLabel + "] 1/3 检索新片 " + done + "/" + tot + "：" + detail);
                } else if ("verify".equals(stage)) {
                    tvStatus.setText("[" + modLabel + "] 2/3 核验 Jable 收录 " + done + "/" + tot + "：" + detail);
                } else if ("localize".equals(stage)) {
                    tvStatus.setText("[" + modLabel + "] 3/3 批量中文化 " + done + "/" + tot + "：" + detail);
                }
            });

            List<Models.VideoItem> fetched = isRookieMode
                    ? VideoFetcher.fetchRookiesAndEnrich(getApplicationContext(), watchlist, config, cb, errs)
                    : VideoFetcher.fetchAndEnrich(getApplicationContext(), watchlist, config, cb, errs);

            runUi(() -> {
                isRunning = false;
                progressBar.setVisibility(View.GONE);
                swipeRefresh.setRefreshing(false);
                if (isRookieMode) {
                    rookieItems = fetched;
                    // Never latch rookieLoaded=true on empty/failed scan!
                    rookieLoaded = !fetched.isEmpty();
                    rookieScannedWithUpcoming = scanIncludedUpcoming;
                } else {
                    top20Items = fetched;
                    watchlistDirtyForTop20 = false;
                    top20ScannedWithUpcoming = scanIncludedUpcoming;
                }
                allItems = fetched;
                syncFlagsFromWatchlist();
                refreshFilteredList();

                int jableCount = 0;
                int jableNewCount = 0;
                int subCount = 0;
                int totalNewCount = 0;
                for (Models.VideoItem it : allItems) {
                    if (it.isNew) totalNewCount++;
                    if (it.jableVerified) {
                        jableCount++;
                        if (it.isNew) jableNewCount++;
                        if (it.jableHasChineseSub) subCount++;
                    }
                }
                int unverifiedCount = allItems.size() - jableCount;
                StringBuilder msg = new StringBuilder();
                msg.append("[").append(modLabel).append("] 扫描完成：Jable 已收录 ")
                        .append(jableCount).append(" 部（未看 ").append(jableNewCount)
                        .append(" · 中字 ").append(subCount).append("）");
                if (unverifiedCount > 0) {
                    msg.append(chipOnlyJable.isChecked()
                            ? "，已隐藏未收录 " + unverifiedCount + " 部"
                            : "，未收录 " + unverifiedCount + " 部（总未看 " + totalNewCount + "）");
                }
                if (!errs.isEmpty()) {
                    if (allItems.isEmpty()) {
                        msg.append("（网络受限，请确认手机已开启可访问 DMM 的代理/VPN）");
                    } else {
                        msg.append(" · 部分源异常(").append(errs.size()).append(")");
                    }
                }
                tvStatus.setText(msg.toString());
                saveSessionCache();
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
            runUi(this::refreshFilteredList);
        });
    }

    private void refreshFilteredList() {
        String kw = etFilter.getText() != null ? etFilter.getText().toString().trim().toLowerCase(Locale.US) : "";
        boolean onlyJable = chipOnlyJable.isChecked();
        boolean onlyNew = chipOnlyNew.isChecked();
        boolean onlySub = chipOnlySub.isChecked();
        boolean onlyFav = chipOnlyFav.isChecked();
        boolean includeUpcoming = chipUpcoming.isChecked();
        int maxAgeDays = config != null ? config.maxAgeDays : 360;

        List<Models.VideoItem> filtered = new ArrayList<>();
        for (Models.VideoItem it : allItems) {
            if (it == null) continue;
            if (onlyJable && !it.jableVerified) continue;
            if (onlyNew && !it.isNew) continue;
            if (onlySub && !it.jableHasChineseSub) continue;
            if (onlyFav && !it.isFavorite) continue;
            if (!includeUpcoming && isUpcomingTag(it.statusTag)) continue;
            if (!JableIndexVerifier.isWithinMaxAge(it, maxAgeDays)) continue;
            if (!kw.isEmpty()) {
                boolean match = containsIgnoreCase(it.actressName, kw)
                        || containsIgnoreCase(it.actressJpName, kw)
                        || containsIgnoreCase(it.code, kw)
                        || containsIgnoreCase(it.title, kw)
                        || containsIgnoreCase(it.translatedTitle, kw)
                        || containsIgnoreCase(it.jableTitle, kw)
                        || containsIgnoreCase(it.summary, kw)
                        || containsIgnoreCase(it.translatedSummary, kw)
                        || containsIgnoreCase(it.studio, kw);
                if (!match) continue;
            }
            filtered.add(it);
        }

        sortFilteredList(filtered, config != null ? config.sortMode : "default");
        adapter.setItems(filtered);

        if (!isRunning && filtered.isEmpty()) {
            emptyStateContainer.setVisibility(View.VISIBLE);
            if (allItems.isEmpty()) {
                tvEmptyTitle.setText("暂未获取到影片数据");
                tvEmptyHint.setText("请确认网络可正常访问 DMM / AV-Wiki，然后点击下方「重新扫描」。");
            } else if (onlyFav) {
                tvEmptyTitle.setText("当前列表暂无收藏影片");
                tvEmptyHint.setText("点击任意卡片右上角的 ☆ 即可收藏心仪影片。");
            } else {
                tvEmptyTitle.setText("当前筛选条件下暂无影片");
                tvEmptyHint.setText("已抓取 " + allItems.size() + " 部作品，可点击「清空筛选」查看全部或放宽筛选条件。");
            }
        } else {
            emptyStateContainer.setVisibility(View.GONE);
        }
    }

    private static boolean isUpcomingTag(String statusTag) {
        return "预约".equals(statusTag) || "新人预约".equals(statusTag);
    }

    private static void sortFilteredList(List<Models.VideoItem> list, String sortMode) {
        String mode = sortMode != null ? sortMode : "default";
        Collections.sort(list, (a, b) -> {
            if ("date_desc".equals(mode)) {
                int cmp = Long.compare(JableIndexVerifier.getJableRecencySortKey(b), JableIndexVerifier.getJableRecencySortKey(a));
                if (cmp != 0) return cmp;
                return Integer.compare(a.actressRank, b.actressRank);
            } else if ("rank".equals(mode)) {
                if (a.actressRank != b.actressRank) return Integer.compare(a.actressRank, b.actressRank);
                return Long.compare(JableIndexVerifier.getJableRecencySortKey(b), JableIndexVerifier.getJableRecencySortKey(a));
            } else if ("sub_first".equals(mode)) {
                if (a.jableHasChineseSub != b.jableHasChineseSub) return a.jableHasChineseSub ? -1 : 1;
                if (a.jableVerified != b.jableVerified) return a.jableVerified ? -1 : 1;
                if (a.isNew != b.isNew) return a.isNew ? -1 : 1;
                return Long.compare(JableIndexVerifier.getJableRecencySortKey(b), JableIndexVerifier.getJableRecencySortKey(a));
            } else {
                if (a.jableVerified != b.jableVerified) return a.jableVerified ? -1 : 1;
                if (a.isNew != b.isNew) return a.isNew ? -1 : 1;
                if (a.actressRank != b.actressRank) return Integer.compare(a.actressRank, b.actressRank);
                return Long.compare(JableIndexVerifier.getJableRecencySortKey(b), JableIndexVerifier.getJableRecencySortKey(a));
            }
        });
    }

    private void updateMaxAgeChipLabel() {
        int d = config != null ? config.maxAgeDays : 360;
        if (d <= 0) chipMaxAge.setText("时间：全部");
        else if (d <= 95) chipMaxAge.setText("时间：近3个月");
        else if (d <= 200) chipMaxAge.setText("时间：近半年");
        else chipMaxAge.setText("时间：1年内");
    }

    private void showMaxAgeDialog() {
        String[] labels = {"1年内（自动过滤1年前旧片）", "近半年（185天内）", "近3个月（90天内）", "全部时间（不限制）"};
        int[] values = {360, 185, 90, 0};
        int cur = config != null ? config.maxAgeDays : 360;
        int checked = cur <= 0 ? 3 : (cur <= 95 ? 2 : (cur <= 200 ? 1 : 0));
        new MaterialAlertDialogBuilder(this)
                .setTitle("选择影片发布时间范围")
                .setSingleChoiceItems(labels, checked, (d, which) -> {
                    config.maxAgeDays = values[which];
                    WatchlistStore.saveConfig(this, config);
                    updateMaxAgeChipLabel();
                    refreshFilteredList();
                    d.dismiss();
                })
                .setNegativeButton("取消", null)
                .show();
    }

    private void updateSortChipLabel() {
        String mode = config != null && config.sortMode != null ? config.sortMode : "default";
        if ("date_desc".equals(mode)) chipSort.setText("排序：Jable最新");
        else if ("rank".equals(mode)) chipSort.setText("排序：女优排名");
        else if ("sub_first".equals(mode)) chipSort.setText("排序：中字优先");
        else chipSort.setText("排序：默认推荐");
    }

    private void showSortModeDialog() {
        String[] labels = {"默认推荐（已收录/未看优先）", "Jable 发布最新优先", "按关注女优排名", "中文字幕优先"};
        String[] values = {"default", "date_desc", "rank", "sub_first"};
        int checked = 0;
        for (int i = 0; i < values.length; i++) {
            if (values[i].equals(config.sortMode)) {
                checked = i;
                break;
            }
        }
        new MaterialAlertDialogBuilder(this)
                .setTitle("选择列表排序方式")
                .setSingleChoiceItems(labels, checked, (d, which) -> {
                    config.sortMode = values[which];
                    WatchlistStore.saveConfig(this, config);
                    updateSortChipLabel();
                    refreshFilteredList();
                    d.dismiss();
                })
                .setNegativeButton("取消", null)
                .show();
    }

    // ==================== Fullscreen HD Cover Viewer ====================

    private void showFullScreenCover(Models.VideoItem item) {
        if (!isAlive() || item == null) return;
        List<String> candidates = CoverLoader.buildCandidateUrls(item);
        if (candidates.isEmpty()) {
            Toast.makeText(this, "该影片暂无封面图片", Toast.LENGTH_SHORT).show();
            return;
        }
        String primaryUrl = candidates.get(0);

        Dialog dlg = new Dialog(this, android.R.style.Theme_Black_NoTitleBar_Fullscreen);
        FrameLayout root = new FrameLayout(this);
        root.setBackgroundColor(Color.parseColor("#F0000000"));

        ImageView iv = new ImageView(this);
        iv.setScaleType(ImageView.ScaleType.FIT_CENTER);
        iv.setLayoutParams(new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
        root.addView(iv);

        ProgressBar pb = new ProgressBar(this);
        FrameLayout.LayoutParams pbLp = new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.CENTER);
        pb.setLayoutParams(pbLp);
        root.addView(pb);

        int dp16 = dp(16);
        int dp12 = dp(12);
        LinearLayout bottomBar = new LinearLayout(this);
        bottomBar.setOrientation(LinearLayout.VERTICAL);
        bottomBar.setBackgroundColor(Color.parseColor("#99000000"));
        bottomBar.setPadding(dp16, dp12, dp16, dp(24));
        FrameLayout.LayoutParams barLp = new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.BOTTOM);
        bottomBar.setLayoutParams(barLp);

        TextView tvInfo = new TextView(this);
        tvInfo.setText(item.getSafeCode() + " · " + (item.actressName != null ? item.actressName : ""));
        tvInfo.setTextColor(Color.WHITE);
        tvInfo.setTextSize(TypedValue.COMPLEX_UNIT_SP, 15);
        tvInfo.setTypeface(null, android.graphics.Typeface.BOLD);
        bottomBar.addView(tvInfo);

        LinearLayout btnRow = new LinearLayout(this);
        btnRow.setOrientation(LinearLayout.HORIZONTAL);
        btnRow.setGravity(Gravity.END);
        LinearLayout.LayoutParams rowLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        rowLp.topMargin = dp(8);
        btnRow.setLayoutParams(rowLp);

        MaterialButton btnOpenRaw = new MaterialButton(this, null, com.google.android.material.R.attr.materialButtonOutlinedStyle);
        btnOpenRaw.setText("浏览器打开原图");
        btnOpenRaw.setTextColor(Color.WHITE);
        btnOpenRaw.setOnClickListener(v -> openUrl(primaryUrl));

        MaterialButton btnClose = new MaterialButton(this);
        btnClose.setText("关闭");
        LinearLayout.LayoutParams clp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        clp.setMarginStart(dp(10));
        btnClose.setLayoutParams(clp);
        btnClose.setOnClickListener(v -> dlg.dismiss());

        btnRow.addView(btnOpenRaw);
        btnRow.addView(btnClose);
        bottomBar.addView(btnRow);
        root.addView(bottomBar);

        iv.setOnClickListener(v -> dlg.dismiss());
        dlg.setContentView(root);
        dlg.show();

        CoverLoader.loadFullHd(this, iv, item, (success, bmp) -> {
            if (!dlg.isShowing()) return;
            pb.setVisibility(View.GONE);
            if (!success) {
                Toast.makeText(this, "高清封面加载失败，可点击「浏览器打开原图」查看", Toast.LENGTH_SHORT).show();
            }
        });
    }

    // ==================== Video Detail BottomSheet ====================

    private void showVideoDetailSheet(Models.VideoItem item) {
        if (!isAlive() || item == null) return;

        BottomSheetDialog sheet = new BottomSheetDialog(this);
        View v = LayoutInflater.from(this).inflate(R.layout.sheet_video_detail, null);
        sheet.setContentView(v);

        View cardCover = v.findViewById(R.id.cardDetailCover);
        ImageView ivCover = v.findViewById(R.id.ivDetailCover);
        TextView tvBadgeNew = v.findViewById(R.id.tvDetailBadgeNew);
        TextView tvCode = v.findViewById(R.id.tvDetailCode);
        MaterialButton btnFav = v.findViewById(R.id.btnDetailFavorite);
        TextView tvJableBadge = v.findViewById(R.id.tvDetailJableBadge);
        TextView tvStatusTag = v.findViewById(R.id.tvDetailStatusTag);
        TextView tvActress = v.findViewById(R.id.tvDetailActress);
        TextView tvMeta = v.findViewById(R.id.tvDetailMeta);
        TextView tvStudioDuration = v.findViewById(R.id.tvDetailStudioDuration);
        TextView tvTitle = v.findViewById(R.id.tvDetailTitle);
        TextView tvSynopsisLabel = v.findViewById(R.id.tvDetailSynopsisLabel);
        MaterialButton btnToggleLang = v.findViewById(R.id.btnDetailToggleLang);
        ProgressBar pbLoading = v.findViewById(R.id.pbDetailLoading);
        TextView tvSynopsis = v.findViewById(R.id.tvDetailSynopsis);

        MaterialButton btnWatch = v.findViewById(R.id.btnDetailWatchJable);
        MaterialButton btnOpenDmm = v.findViewById(R.id.btnDetailOpenDmm);
        MaterialButton btnReverify = v.findViewById(R.id.btnDetailReverify);
        MaterialButton btnCopy = v.findViewById(R.id.btnDetailCopyCode);
        MaterialButton btnToggleSeen = v.findViewById(R.id.btnDetailToggleSeen);
        MaterialButton btnFollowRookie = v.findViewById(R.id.btnDetailFollowRookie);

        final boolean[] showOriginalJp = {false};
        final boolean[] detailLoadFailed = {false};

        final Runnable bindUi = () -> {
            if (!sheet.isShowing() && !isAlive()) return;
            String safeCode = item.getSafeCode();
            tvCode.setText(!safeCode.isEmpty() ? safeCode : "(无番号)");

            tvBadgeNew.setText(item.isNew ? "新片" : "已看");
            applyPillColor(tvBadgeNew, ContextCompat.getColor(this,
                    item.isNew ? R.color.badge_new_bg : R.color.badge_seen_bg));

            if (item.jableVerified) {
                tvJableBadge.setText(item.jableHasChineseSub ? "Jable中字" : "Jable已收录");
                applyPillColor(tvJableBadge, ContextCompat.getColor(this,
                        item.jableHasChineseSub ? R.color.jable_sub_badge_bg : R.color.jable_badge_bg));
                btnWatch.setText("播放 Jable");
            } else {
                tvJableBadge.setText("Jable未收录");
                applyPillColor(tvJableBadge, ContextCompat.getColor(this, R.color.badge_seen_bg));
                btnWatch.setText("尝试播放 Jable");
            }

            tvStatusTag.setText(item.statusTag != null ? item.statusTag : "");
            String actText = item.isRookie
                    ? (("重点新人".equals(item.source) ? "重点新秀 · " : "新人 · ") + (item.actressName != null ? item.actressName : ""))
                    : ("#" + item.actressRank + " " + (item.actressName != null ? item.actressName : ""));
            tvActress.setText(actText);
            tvMeta.setText("Jable发布：" + item.getDisplayJablePublished()
                    + " · 来源：" + (item.source != null ? item.source : "-"));

            StringBuilder sd = new StringBuilder();
            if (item.studio != null && !item.studio.isEmpty()) sd.append("厂商：").append(item.studio);
            if (item.duration != null && !item.duration.isEmpty()) {
                if (sd.length() > 0) sd.append("   ·   ");
                sd.append("时长：").append(item.duration);
            }
            if (sd.length() > 0) {
                tvStudioDuration.setText(sd.toString());
                tvStudioDuration.setVisibility(View.VISIBLE);
            } else {
                tvStudioDuration.setVisibility(View.GONE);
            }

            String fallbackEmpty = detailLoadFailed[0]
                    ? "（未能加载 DMM 完整简介，可点击下方「重新核验并翻译」重试）"
                    : (item.detailLoaded ? "（暂无剧情简介）" : "正在加载 DMM 完整剧情简介...");
            if (showOriginalJp[0]) {
                String origTitle = item.getOriginalTitle();
                tvTitle.setText(!origTitle.isEmpty() ? origTitle : "(暂无原文标题)");
                tvSynopsisLabel.setText("剧情简介（日文原文）");
                btnToggleLang.setText("切换中文译文");
                String origSyn = item.getOriginalSynopsis();
                tvSynopsis.setText(!origSyn.isEmpty() ? origSyn : fallbackEmpty);
            } else {
                String zhTitle = item.getDisplayTitle();
                tvTitle.setText(!zhTitle.isEmpty() ? zhTitle : "(暂无标题)");
                tvSynopsisLabel.setText("剧情简介（中文译文）");
                btnToggleLang.setText("查看日文原文");
                String zhSyn = item.getLocalizedSynopsis();
                tvSynopsis.setText(!zhSyn.isEmpty() ? zhSyn : fallbackEmpty);
            }

            btnFav.setText(item.isFavorite ? "★ 已收藏" : "☆ 收藏");
            btnFav.setTextColor(ContextCompat.getColor(this,
                    item.isFavorite ? R.color.favorite_gold : R.color.text_primary));
            btnToggleSeen.setText(item.isNew ? "标为已看" : "取消已看");

            boolean canFollow = item.isRookie && item.actressName != null && !item.actressName.isEmpty()
                    && !"潜力新人".equals(item.actressName);
            btnFollowRookie.setVisibility(canFollow ? View.VISIBLE : View.GONE);
        };

        CoverLoader.loadFullHd(this, ivCover, item, null);
        bindUi.run();

        cardCover.setOnClickListener(clicked -> showFullScreenCover(item));

        btnToggleLang.setOnClickListener(clicked -> {
            showOriginalJp[0] = !showOriginalJp[0];
            bindUi.run();
        });

        btnFav.setOnClickListener(clicked -> {
            toggleFavorite(item);
            bindUi.run();
        });

        btnWatch.setOnClickListener(clicked -> {
            if (!item.jableVerified) {
                Toast.makeText(this, "该番号暂未在 Jable 索引中确认，尝试打开默认地址", Toast.LENGTH_SHORT).show();
            }
            openUrl(item.getJableUrl());
        });

        btnOpenDmm.setOnClickListener(clicked -> openUrl(item.detailUrl));
        btnCopy.setOnClickListener(clicked -> copyCodeToClipboard(item.getSafeCode()));

        btnToggleSeen.setOnClickListener(clicked -> {
            String code = item.getSafeCode();
            if (code.isEmpty()) return;
            if (item.isNew) {
                watchlist.seenCodes.add(code);
                Toast.makeText(this, "已标为已看：" + code, Toast.LENGTH_SHORT).show();
            } else {
                watchlist.seenCodes.remove(code);
                Toast.makeText(this, "已恢复为未看新片：" + code, Toast.LENGTH_SHORT).show();
            }
            WatchlistStore.saveAsync(this, watchlist);
            syncFlagsFromWatchlist();
            refreshFilteredList();
            bindUi.run();
        });

        btnFollowRookie.setOnClickListener(clicked -> followRookieActress(item));

        btnReverify.setOnClickListener(clicked -> {
            btnReverify.setEnabled(false);
            btnReverify.setText("核验翻译中...");
            pbLoading.setVisibility(View.VISIBLE);
            bgExec.execute(() -> {
                boolean verifyOk = JableIndexVerifier.verifySingle(getApplicationContext(), item, config);
                VideoFetcher.fetchDmmDetail(getApplicationContext(), item, false);
                TextLocalizer.forceLocalizeItem(getApplicationContext(), item);
                runUi(() -> {
                    pbLoading.setVisibility(View.GONE);
                    btnReverify.setEnabled(true);
                    btnReverify.setText("重新核验并翻译");
                    if (sheet.isShowing()) {
                        CoverLoader.loadFullHd(this, ivCover, item, null);
                        bindUi.run();
                    }
                    refreshFilteredList();
                    String tip = verifyOk
                            ? (item.jableVerified ? "核验成功：Jable 已收录并更新译文" : "核验完成：Jable 暂未收录，译文已更新")
                            : "核验网络受限（已保留原有译文），可查看探测诊断";
                    Toast.makeText(this, tip, Toast.LENGTH_LONG).show();
                });
            });
        });

        sheet.show();

        // Load full DMM detail synopsis, studio & duration on demand
        if (!item.detailLoaded) {
            pbLoading.setVisibility(View.VISIBLE);
            bgExec.execute(() -> {
                boolean ok = VideoFetcher.fetchDmmDetail(getApplicationContext(), item, config.autoTranslateChinese);
                runUi(() -> {
                    detailLoadFailed[0] = !ok && !item.detailLoaded;
                    pbLoading.setVisibility(View.GONE);
                    if (sheet.isShowing()) {
                        bindUi.run();
                    }
                    refreshFilteredList();
                });
            });
        }
    }

    private static void applyPillColor(TextView tv, int color) {
        if (tv.getBackground() instanceof GradientDrawable) {
            ((GradientDrawable) tv.getBackground().mutate()).setColor(color);
        } else {
            tv.setBackgroundColor(color);
        }
    }

    // ==================== Menu Dialogs ====================

    private void confirmMarkAllSeen() {
        boolean onlyJable = chipOnlyJable.isChecked();
        List<Models.VideoItem> targets = new ArrayList<>();
        for (Models.VideoItem it : allItems) {
            if (it == null) continue;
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
                        String code = it.getSafeCode();
                        if (!code.isEmpty()) watchlist.seenCodes.add(code);
                    }
                    WatchlistStore.saveAsync(this, watchlist);
                    syncFlagsFromWatchlist();
                    refreshFilteredList();
                    Toast.makeText(this, "已将 " + finalNew + " 部新片记入已看列表", Toast.LENGTH_SHORT).show();
                })
                .setNegativeButton("取消", null)
                .show();
    }

    private void showSeenHistoryDialog() {
        List<String> codes = new ArrayList<>(watchlist.seenCodes);
        Collections.sort(codes);
        if (codes.isEmpty()) {
            Toast.makeText(this, "当前没有任何已看记录", Toast.LENGTH_SHORT).show();
            return;
        }
        final String[] itemsArr = codes.toArray(new String[0]);
        final boolean[] checked = new boolean[itemsArr.length];

        new MaterialAlertDialogBuilder(this)
                .setTitle("已看记录管理（共 " + codes.size() + " 部）")
                .setMultiChoiceItems(itemsArr, checked, (d, which, isChecked) -> checked[which] = isChecked)
                .setPositiveButton("取消选中已看", (d, w) -> {
                    int removed = 0;
                    for (int i = 0; i < itemsArr.length; i++) {
                        if (checked[i] && watchlist.seenCodes.remove(itemsArr[i])) {
                            removed++;
                        }
                    }
                    if (removed > 0) {
                        WatchlistStore.saveAsync(this, watchlist);
                        syncFlagsFromWatchlist();
                        refreshFilteredList();
                        Toast.makeText(this, "已恢复 " + removed + " 部作品为未看新片", Toast.LENGTH_SHORT).show();
                    } else {
                        Toast.makeText(this, "未勾选任何番号", Toast.LENGTH_SHORT).show();
                    }
                })
                .setNeutralButton("清空全部已看", (d, w) -> new MaterialAlertDialogBuilder(this)
                        .setTitle("确认清空全部已看记录？")
                        .setMessage("清空后所有 " + codes.size() + " 部影片将重新标记为「新片」，不会影响关注女优名单与收藏。")
                        .setPositiveButton("确认清空", (d2, w2) -> {
                            watchlist.seenCodes.clear();
                            WatchlistStore.saveAsync(this, watchlist);
                            syncFlagsFromWatchlist();
                            refreshFilteredList();
                            Toast.makeText(this, "已清空全部已看记录", Toast.LENGTH_SHORT).show();
                        })
                        .setNegativeButton("取消", null)
                        .show())
                .setNegativeButton("关闭", null)
                .show();
    }

    private void showSearchAndCacheDialog() {
        View v = LayoutInflater.from(this).inflate(R.layout.dialog_search_cache_settings, null);
        Spinner spProvider = v.findViewById(R.id.spSearchProvider);
        TextInputEditText etApiKey = v.findViewById(R.id.etSearchApiKey);
        MaterialButton btnShowDiag = v.findViewById(R.id.btnShowDiag);
        TextView tvCacheStats = v.findViewById(R.id.tvCacheStats);
        MaterialButton btnClearUnverified = v.findViewById(R.id.btnClearUnverified);
        MaterialButton btnClearAllJable = v.findViewById(R.id.btnClearAllJable);
        MaterialButton btnClearTrans = v.findViewById(R.id.btnClearTrans);
        MaterialButton btnClearCovers = v.findViewById(R.id.btnClearCovers);

        String[] providers = {
                "自动免费多引擎 (Yahoo JP → Bing → DDG Lite)",
                "Serper.dev Google API (需 API Key)",
                "Brave Search API (需 API Key)"
        };
        spProvider.setAdapter(new ArrayAdapter<>(this, android.R.layout.simple_spinner_dropdown_item, providers));
        spProvider.setSelection("serper".equalsIgnoreCase(config.searchApiProvider) ? 1
                : "brave".equalsIgnoreCase(config.searchApiProvider) ? 2 : 0);
        etApiKey.setText(config.searchApiKey != null ? config.searchApiKey : "");

        Runnable refreshStats = () -> {
            JableIndexVerifier.CacheStats js = JableIndexVerifier.getCacheStats(this);
            int trCnt = TextLocalizer.getCacheCount(this);
            long trBytes = TextLocalizer.getCacheSizeBytes(this);
            long covBytes = CoverLoader.getDiskCacheSizeBytes(this);
            String txt = String.format(Locale.CHINA,
                    "· Jable 索引缓存：%d 条（已收录 %d / 中字 %d / 未收录 %d，%s）\n"
                            + "· 中文翻译缓存：%d 条（%s）\n"
                            + "· 高清封面磁盘缓存：%s（上限 50 MB）",
                    js.totalCount, js.verifiedCount, js.chineseSubCount, js.unverifiedCount, formatBytes(js.sizeBytes),
                    trCnt, formatBytes(trBytes),
                    formatBytes(covBytes));
            tvCacheStats.setText(txt);
        };
        refreshStats.run();

        btnShowDiag.setOnClickListener(b -> new MaterialAlertDialogBuilder(this)
                .setTitle("上次 Jable 核验探测诊断")
                .setMessage(JableIndexVerifier.getLastDiagnosticReport())
                .setPositiveButton("知道了", null)
                .show());

        btnClearUnverified.setOnClickListener(b -> {
            int n = JableIndexVerifier.clearUnverifiedCache(this);
            refreshStats.run();
            Toast.makeText(this, "已清理 " + n + " 条未收录缓存，刷新即可重查", Toast.LENGTH_SHORT).show();
        });

        btnClearAllJable.setOnClickListener(b -> {
            int n = JableIndexVerifier.clearAllCache(this);
            refreshStats.run();
            Toast.makeText(this, "已清空全部 " + n + " 条 Jable 索引缓存", Toast.LENGTH_SHORT).show();
        });

        btnClearTrans.setOnClickListener(b -> {
            int n = TextLocalizer.clearCache(this);
            refreshStats.run();
            Toast.makeText(this, "已清空 " + n + " 条翻译缓存", Toast.LENGTH_SHORT).show();
        });

        btnClearCovers.setOnClickListener(b -> {
            CoverLoader.clearCache(this);
            refreshStats.run();
            Toast.makeText(this, "已清空本地封面缓存", Toast.LENGTH_SHORT).show();
        });

        new MaterialAlertDialogBuilder(this)
                .setTitle("核验引擎与缓存管理")
                .setView(v)
                .setPositiveButton("保存引擎配置", (d, w) -> {
                    int pos = spProvider.getSelectedItemPosition();
                    config.searchApiProvider = pos == 1 ? "serper" : pos == 2 ? "brave" : "auto";
                    config.searchApiKey = etApiKey.getText() != null ? etApiKey.getText().toString().trim() : "";
                    WatchlistStore.saveConfig(this, config);
                    Toast.makeText(this, "核验引擎设置已保存", Toast.LENGTH_SHORT).show();
                })
                .setNegativeButton("关闭", null)
                .show();
    }

    private void showPushAndScheduleDialog() {
        View v = LayoutInflater.from(this).inflate(R.layout.dialog_push_settings, null);
        MaterialSwitch swDaily = v.findViewById(R.id.swDailySchedule);
        View btnNotif = v.findViewById(R.id.btnNotifSettings);
        View btnBattery = v.findViewById(R.id.btnBatterySettings);
        Spinner spChannel = v.findViewById(R.id.spChannel);
        TextInputEditText etToken = v.findViewById(R.id.etToken);
        MaterialButton btnTestPush = v.findViewById(R.id.btnTestPush);

        swDaily.setChecked(config.dailyScheduleEnabled);
        btnNotif.setOnClickListener(btn -> openAppNotificationSettings());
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

        btnTestPush.setOnClickListener(btn -> {
            Models.PushConfig tempCfg = new Models.PushConfig();
            int pos = spChannel.getSelectedItemPosition();
            tempCfg.channel = pos == 1 ? "pushplus" : pos == 2 ? "serverchan" : pos == 3 ? "wecom" : "none";
            tempCfg.tokenOrUrl = etToken.getText() != null ? etToken.getText().toString().trim() : "";
            btnTestPush.setEnabled(false);
            btnTestPush.setText("正在发送测试...");
            bgExec.execute(() -> {
                try {
                    String res = WeChatPusher.sendTestPush(tempCfg);
                    runUi(() -> {
                        btnTestPush.setEnabled(true);
                        btnTestPush.setText("发送测试推送");
                        Toast.makeText(this, "测试成功：" + res, Toast.LENGTH_LONG).show();
                    });
                } catch (Exception e) {
                    runUi(() -> {
                        btnTestPush.setEnabled(true);
                        btnTestPush.setText("发送测试推送");
                        new MaterialAlertDialogBuilder(this)
                                .setTitle("测试推送失败")
                                .setMessage(e.getMessage() != null ? e.getMessage() : "网络异常")
                                .setPositiveButton("知道了", null)
                                .show();
                    });
                }
            });
        });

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

    private void openAppNotificationSettings() {
        try {
            Intent intent = new Intent();
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
                intent.setAction(Settings.ACTION_APP_NOTIFICATION_SETTINGS);
                intent.putExtra(Settings.EXTRA_APP_PACKAGE, getPackageName());
            } else {
                intent.setAction(Settings.ACTION_APPLICATION_DETAILS_SETTINGS);
                intent.setData(Uri.parse("package:" + getPackageName()));
            }
            startActivity(intent);
        } catch (Exception e) {
            Toast.makeText(this, "无法打开系统通知设置", Toast.LENGTH_SHORT).show();
        }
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
        int maxAgeDays = config != null ? config.maxAgeDays : 360;
        List<Models.VideoItem> toSend = new ArrayList<>();
        for (Models.VideoItem it : allItems) {
            if (it == null) continue;
            if (onlyJable && !it.jableVerified) continue;
            if (!JableIndexVerifier.isWithinMaxAge(it, maxAgeDays)) continue;
            if (it.isNew) toSend.add(it);
        }
        if (toSend.isEmpty()) {
            for (Models.VideoItem it : allItems) {
                if (it == null) continue;
                if (onlyJable && !it.jableVerified) continue;
                if (!JableIndexVerifier.isWithinMaxAge(it, maxAgeDays)) continue;
                toSend.add(it);
                if (toSend.size() >= 5) break;
            }
        }
        if (toSend.isEmpty()) {
            Toast.makeText(this, "请先刷新抓取新片后再推送", Toast.LENGTH_SHORT).show();
            return;
        }
        final String modLabel = (activeModule == 1) ? "强力新晋法师" : "顶级施法材料";
        Toast.makeText(this, "正在发送微信推送...", Toast.LENGTH_SHORT).show();
        bgExec.execute(() -> {
            try {
                String res = WeChatPusher.push(config, toSend, modLabel);
                runUi(() -> new MaterialAlertDialogBuilder(this)
                        .setTitle("推送结果")
                        .setMessage(res)
                        .setPositiveButton("知道了", null)
                        .show());
            } catch (Exception e) {
                runUi(() -> new MaterialAlertDialogBuilder(this)
                        .setTitle("推送失败")
                        .setMessage(e.getMessage() != null ? e.getMessage() : "网络异常")
                        .setPositiveButton("知道了", null)
                        .show());
            }
        });
    }

    private void showExportImportDialog() {
        String[] options = {
                "导出 watchlist.json 到文件（与 Windows 版互通）",
                "从文件导入 watchlist.json",
                "复制 watchlist.json 到剪贴板（微信快传）",
                "从剪贴板导入 watchlist.json"
        };
        new MaterialAlertDialogBuilder(this)
                .setTitle("名单导出 / 导入（Windows ↔ Android 互通）")
                .setItems(options, (d, which) -> {
                    if (which == 0) {
                        exportDocLauncher.launch("watchlist.json");
                    } else if (which == 1) {
                        importDocLauncher.launch(new String[]{"application/json", "text/plain", "*/*"});
                    } else if (which == 2) {
                        try {
                            String json = WatchlistStore.exportWatchlistJson(watchlist);
                            ClipboardManager cm = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
                            if (cm != null) {
                                cm.setPrimaryClip(ClipData.newPlainText("watchlist.json", json));
                                Toast.makeText(this, "已复制完整 watchlist.json 到剪贴板", Toast.LENGTH_LONG).show();
                            }
                        } catch (Exception e) {
                            Toast.makeText(this, "导出失败：" + e.getMessage(), Toast.LENGTH_LONG).show();
                        }
                    } else if (which == 3) {
                        ClipboardManager cm = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
                        if (cm == null || !cm.hasPrimaryClip() || cm.getPrimaryClip() == null
                                || cm.getPrimaryClip().getItemCount() == 0) {
                            Toast.makeText(this, "剪贴板为空", Toast.LENGTH_SHORT).show();
                            return;
                        }
                        CharSequence cs = cm.getPrimaryClip().getItemAt(0).coerceToText(this);
                        String txt = cs != null ? cs.toString() : "";
                        if (txt.trim().isEmpty()) {
                            Toast.makeText(this, "剪贴板内容为空", Toast.LENGTH_SHORT).show();
                            return;
                        }
                        promptImportMode(txt);
                    }
                })
                .setNegativeButton("取消", null)
                .show();
    }

    private void promptImportMode(String json) {
        if (!isAlive()) return;
        new MaterialAlertDialogBuilder(this)
                .setTitle("选择导入方式")
                .setMessage("兼容 Windows 与 Android 版的 watchlist.json（含关注女优、已看去重与收藏列表）。\n\n· 合并导入：保留现有数据并追加新条目\n· 覆盖导入：完全替换为导入文件内容")
                .setPositiveButton("合并导入（推荐）", (d, w) -> executeImport(json, true))
                .setNeutralButton("覆盖导入", (d, w) -> executeImport(json, false))
                .setNegativeButton("取消", null)
                .show();
    }

    private void executeImport(String json, boolean merge) {
        WatchlistStore.ImportResult res = WatchlistStore.importWatchlistJson(this, watchlist, json, merge);
        if (!res.success) {
            new MaterialAlertDialogBuilder(this)
                    .setTitle("导入失败")
                    .setMessage(res.message)
                    .setPositiveButton("知道了", null)
                    .show();
            return;
        }
        syncFlagsFromWatchlist();
        refreshFilteredList();
        if (activeModule == 0) {
            watchlistDirtyForTop20 = false;
            Toast.makeText(this, res.message, Toast.LENGTH_LONG).show();
            startScan();
        } else {
            top20Items.clear();
            watchlistDirtyForTop20 = true;
            new MaterialAlertDialogBuilder(this)
                    .setTitle("导入完成")
                    .setMessage(res.message + "\n\n切回「顶级施法材料」后将自动按新名单刷新。")
                    .setPositiveButton("知道了", null)
                    .show();
        }
    }

    private void showThemeDialog() {
        String[] labels = {"跟随系统", "浅色模式", "深色模式"};
        String[] values = {"system", "light", "dark"};
        int checked = 0;
        for (int i = 0; i < values.length; i++) {
            if (values[i].equalsIgnoreCase(config.themeMode)) {
                checked = i;
                break;
            }
        }
        new MaterialAlertDialogBuilder(this)
                .setTitle("主题外观设置")
                .setSingleChoiceItems(labels, checked, (d, which) -> {
                    String nextMode = values[which];
                    d.dismiss();
                    if (!nextMode.equalsIgnoreCase(config.themeMode)) {
                        config.themeMode = nextMode;
                        WatchlistStore.saveConfig(this, config);
                        saveSessionCache();
                        applyThemeMode(nextMode);
                        recreate();
                    }
                })
                .setNegativeButton("取消", null)
                .show();
    }

    private static boolean containsIgnoreCase(String s, String kwLower) {
        return s != null && !s.isEmpty() && s.toLowerCase(Locale.US).contains(kwLower);
    }

    private static String formatBytes(long bytes) {
        if (bytes < 1024L) return bytes + " B";
        if (bytes < 1024L * 1024L) return String.format(Locale.US, "%.1f KB", bytes / 1024.0);
        return String.format(Locale.US, "%.2f MB", bytes / (1024.0 * 1024.0));
    }

    private int dp(int value) {
        return Math.round(value * getResources().getDisplayMetrics().density);
    }
}
