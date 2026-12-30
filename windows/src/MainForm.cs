using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace JableTop20Tracker
{
    public class MainForm : Form
    {
        Button btnCheck, btnMarkSeen, btnPush, btnEditList, btnUpdate, btnTools;
        Button btnTabTop20, btnTabRookies;
        Button btnDetailPlay, btnDetailFav, btnDetailSeen, btnAddRookie, btnToggleLang, btnDetailCopyCode;
        CheckBox chkOnlyNew, chkOnlyJable, chkOnlySub, chkOnlyFav, chkUpcoming;
        ComboBox cboSort, cboMaxAge;
        TextBox txtFilter, txtDetailIntro;
        ProgressBar progressBar;
        Label lblStatus, lblDetailHeader, lblDetailMeta, lblCoverHint, lblSearch, lblSort, lblMaxAge;
        PictureBox picDetailCover;
        Panel detailPanel, coverFrame, detailInfoHeader, bottomPanel;
        FlowLayoutPanel topPanel, modulePanel, filterPanel, detailActionBar;
        SplitContainer mainSplit;
        ToolTip statusTip;
        DataGridView grid;
        ContextMenuStrip gridContextMenu, toolsMenu;
        ToolStripMenuItem miCtxFav, miCtxSeen, miCtxAddRookie;
        ToolStripMenuItem miThemeSystem, miThemeLight, miThemeDark;

        // Cached fonts (disposed cleanly in OnFormClosed to prevent GDI handle leaks)
        Font fontBase, fontTabBold, fontCompact, fontCompactBold, fontCodeBold, fontHeader, fontMeta, fontIntro, fontMenu;

        WatchlistData watchlist;
        PushConfig config;
        List<VideoItem> top20Items = new List<VideoItem>();
        List<VideoItem> rookieItems = new List<VideoItem>();
        List<VideoItem> allItems = new List<VideoItem>();
        int activeModule = 0; // 0 = 顶级施法材料, 1 = 强力新晋法师
        bool rookieLoaded = false;
        bool isRunning = false;
        bool showOriginalJp = false;
        int bgEnrichSeq = 0;
        int coverLoadSeq = 0;
        string currentCoverKey = "";
        byte[] currentCoverBytes = null;
        string lastProbeDiag = "";
        CancellationTokenSource scanCts = null;
        readonly HashSet<string> loadingIntroCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public MainForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            Text = "J助手 v" + AppMeta.Version;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Rectangle initWa = Screen.PrimaryScreen.WorkingArea;
            MinimumSize = new Size(
                Math.Min(UiScale.S(860), Math.Max(480, initWa.Width - 40)),
                Math.Min(UiScale.S(540), Math.Max(360, initWa.Height - 40)));
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            fontBase = new Font("Microsoft YaHei UI", 9.5f);
            fontTabBold = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold);
            fontCompact = new Font("Microsoft YaHei UI", 8.8f);
            fontCompactBold = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold);
            fontCodeBold = new Font("Consolas", 9.2f, FontStyle.Bold);
            fontHeader = new Font("Microsoft YaHei UI", 12.2f, FontStyle.Bold);
            fontMeta = new Font("Microsoft YaHei UI", 8.6f);
            fontIntro = new Font("Microsoft YaHei UI", 12.5f);
            fontMenu = new Font("Microsoft YaHei UI", 9.5f);
            Font = fontBase;

            watchlist = Storage.LoadWatchlist();
            config = Storage.LoadConfig();
            AppTheme.SetMode(config.themeMode);
            BackColor = AppTheme.WindowBg;

            RestoreWindowBounds();
            BuildUI();
            ApplyTheme();
            HandleCreated += (s, e) => AppTheme.ApplyTitleBar(this);
            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;

            UpdateStatus(string.Format("就绪：已加载 {0} 位女优，已去重 {1} 个历史番号，已收藏 {2} 部。正在自动启动扫描...",
                watchlist.top20.Count, watchlist.seenVideoCodes.Count, watchlist.favoriteCodes.Count));

            Shown += async (s, e) =>
            {
                AppTheme.ApplyTitleBar(this);
                RestoreSplitterDistance();
                UpdateCoverFrameHeight();
                AppUpdater.CheckOnLaunchIfNeeded(this, config, UpdateStatus);
                await RunCheckAsync();
            };
            SizeChanged += (s, e) => UpdateCoverFrameHeight();
        }

        void SafeBeginInvoke(Action action)
        {
            if (action == null || IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke((Action)(() =>
                {
                    if (!IsDisposed) action();
                }));
            }
            catch { }
        }

        void RestoreWindowBounds()
        {
            Rectangle primaryWa = Screen.PrimaryScreen.WorkingArea;
            int defW = Math.Min(UiScale.S(1200), (int)(primaryWa.Width * 0.90));
            int defH = Math.Min(UiScale.S(700), (int)(primaryWa.Height * 0.88));
            defW = Math.Max(MinimumSize.Width, Math.Min(defW, primaryWa.Width));
            defH = Math.Max(MinimumSize.Height, Math.Min(defH, primaryWa.Height));
            Size = new Size(defW, defH);

            bool shouldMaximize = config.windowMaximized || config.windowW <= 0 || config.windowH <= 0;

            if (config.windowW >= MinimumSize.Width && config.windowH >= MinimumSize.Height)
            {
                var targetRect = new Rectangle(config.windowX, config.windowY, config.windowW, config.windowH);
                bool intersectsAnyScreen = false;
                Rectangle chosenArea = primaryWa;
                foreach (var scr in Screen.AllScreens)
                {
                    var inter = Rectangle.Intersect(scr.WorkingArea, targetRect);
                    if (inter.Width >= 200 && inter.Height >= 150)
                    {
                        intersectsAnyScreen = true;
                        chosenArea = scr.WorkingArea;
                        break;
                    }
                }

                if (intersectsAnyScreen)
                {
                    // If a previous build saved oversized bounds exceeding the working area, open maximized cleanly
                    if (config.windowW >= chosenArea.Width || config.windowH >= chosenArea.Height)
                    {
                        shouldMaximize = true;
                    }
                    int maxNormalW = Math.Max(MinimumSize.Width, (int)(chosenArea.Width * 0.94));
                    int maxNormalH = Math.Max(MinimumSize.Height, (int)(chosenArea.Height * 0.92));
                    int w = Math.Max(MinimumSize.Width, Math.Min(config.windowW, maxNormalW));
                    int h = Math.Max(MinimumSize.Height, Math.Min(config.windowH, maxNormalH));
                    int x = Math.Max(chosenArea.Left, Math.Min(chosenArea.Right - w, config.windowX));
                    int y = Math.Max(chosenArea.Top, Math.Min(chosenArea.Bottom - h, config.windowY));
                    StartPosition = FormStartPosition.Manual;
                    Location = new Point(x, y);
                    Size = new Size(w, h);
                }
            }

            if (shouldMaximize)
            {
                WindowState = FormWindowState.Maximized;
            }
        }

        void RestoreSplitterDistance()
        {
            try
            {
                int w = mainSplit.Width;
                if (w > UiScale.S(680))
                {
                    mainSplit.Panel1MinSize = UiScale.S(310);
                    mainSplit.Panel2MinSize = UiScale.S(420);
                    int target = config.splitterDistance > 0 ? config.splitterDistance : (int)(w * 0.34);
                    int maxDist = w - mainSplit.Panel2MinSize - mainSplit.SplitterWidth;
                    int clamped = Math.Max(mainSplit.Panel1MinSize, Math.Min(maxDist, target));
                    mainSplit.SplitterDistance = clamped;
                }
            }
            catch { }
        }

        void SaveWindowLayout()
        {
            try
            {
                config.windowMaximized = (WindowState == FormWindowState.Maximized);
                Rectangle bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                if (bounds.Width >= MinimumSize.Width && bounds.Height >= MinimumSize.Height)
                {
                    config.windowX = bounds.X;
                    config.windowY = bounds.Y;
                    config.windowW = bounds.Width;
                    config.windowH = bounds.Height;
                }
                if (mainSplit != null && mainSplit.SplitterDistance >= UiScale.S(250))
                {
                    config.splitterDistance = mainSplit.SplitterDistance;
                }
                Storage.SaveConfig(config);
            }
            catch { }
        }

        void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (AppTheme.Refresh())
            {
                SafeBeginInvoke(() => ApplyTheme());
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.F5)
            {
                e.Handled = true;
                if (!isRunning) { var _ = RunCheckAsync(); }
                return;
            }
            if (e.Control && e.KeyCode == Keys.F)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (txtFilter != null)
                {
                    txtFilter.Focus();
                    txtFilter.SelectAll();
                }
                return;
            }
            if (e.KeyCode == Keys.Escape)
            {
                if (txtFilter != null && txtFilter.Text.Length > 0)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    txtFilter.Text = "";
                    if (grid != null) grid.Focus();
                    return;
                }
            }
            if (e.KeyCode == Keys.Enter)
            {
                var active = ActiveControl;
                if (!(active is TextBox) && !(active is Button) && !(active is ComboBox))
                {
                    var it = SelectedItem();
                    if (it != null)
                    {
                        e.Handled = true;
                        e.SuppressKeyPress = true;
                        OpenUrl(it.JableUrl);
                        return;
                    }
                }
            }
            base.OnKeyDown(e);
        }

        void BuildUI()
        {
            topPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = UiScale.P(10, 7, 10, 5),
                BackColor = AppTheme.SurfaceBg,
                WrapContents = true
            };

            btnCheck = MakeButton("立即扫描", AppTheme.AccentPrimary, Color.White);
            btnCheck.MinimumSize = UiScale.Sz(0, 32);
            btnCheck.Padding = UiScale.P(12, 4, 12, 4);
            btnCheck.Click += async (s, e) =>
            {
                if (isRunning)
                {
                    CancelRunningScan();
                }
                else
                {
                    await RunCheckAsync();
                }
            };

            btnMarkSeen = MakeButton("标记新片为已看", AppTheme.AccentGreen, Color.White);
            btnMarkSeen.MinimumSize = UiScale.Sz(0, 32);
            btnMarkSeen.Padding = UiScale.P(12, 4, 12, 4);
            btnMarkSeen.Enabled = false;
            btnMarkSeen.Click += (s, e) => MarkAllNewAsSeen();

            btnPush = MakeButton("微信推送", AppTheme.BtnNeutralBg, AppTheme.BtnNeutralFg);
            btnPush.MinimumSize = UiScale.Sz(0, 32);
            btnPush.Padding = UiScale.P(10, 4, 10, 4);
            btnPush.Click += (s, e) =>
            {
                string modTitle = activeModule == 1 ? "强力新晋法师" : "顶级施法材料";
                AppDialogs.ShowPushDialog(this, config, allItems, watchlist, chkOnlyJable.Checked, modTitle, () => RefreshGrid());
            };

            btnEditList = MakeButton("女优名单", AppTheme.BtnNeutralBg, AppTheme.BtnNeutralFg);
            btnEditList.MinimumSize = UiScale.Sz(0, 32);
            btnEditList.Padding = UiScale.P(10, 4, 10, 4);
            btnEditList.Click += async (s, e) => await OpenManageActressesDialogAsync();

            btnUpdate = MakeButton("检查更新", AppTheme.BtnNeutralBg, AppTheme.BtnNeutralFg);
            btnUpdate.MinimumSize = UiScale.Sz(0, 32);
            btnUpdate.Padding = UiScale.P(10, 4, 10, 4);
            btnUpdate.Click += async (s, e) => await AppUpdater.CheckManuallyAsync(this, config, btnUpdate, UpdateStatus);

            BuildToolsMenu();
            btnTools = MakeButton("⚙ 工具与设置 ▾", AppTheme.BtnNeutralBg, AppTheme.BtnNeutralFg);
            btnTools.MinimumSize = UiScale.Sz(0, 32);
            btnTools.Padding = UiScale.P(10, 4, 10, 4);
            btnTools.Click += (s, e) =>
            {
                AppTheme.StyleMenuStrip(toolsMenu);
                toolsMenu.Show(btnTools, new Point(0, btnTools.Height));
            };

            topPanel.Controls.AddRange(new Control[] { btnCheck, btnMarkSeen, btnPush, btnEditList, btnUpdate, btnTools });

            modulePanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = UiScale.P(6, 5, 6, 4),
                BackColor = AppTheme.WindowBg,
                WrapContents = true
            };

            btnTabTop20 = MakeButton("★ 顶级施法材料", AppTheme.AccentPrimary, Color.White);
            btnTabTop20.MinimumSize = UiScale.Sz(0, 30);
            btnTabTop20.Padding = UiScale.P(10, 3, 10, 3);
            btnTabTop20.Margin = UiScale.P(0, 0, 6, 2);
            btnTabTop20.Font = fontTabBold;
            btnTabTop20.Click += async (s, e) => await SwitchModuleAsync(0);

            btnTabRookies = MakeButton("✦ 强力新晋法师", AppTheme.BtnCardBg, AppTheme.TextBody);
            btnTabRookies.MinimumSize = UiScale.Sz(0, 30);
            btnTabRookies.Padding = UiScale.P(10, 3, 10, 3);
            btnTabRookies.Margin = UiScale.P(0, 0, 0, 2);
            btnTabRookies.Font = fontTabBold;
            btnTabRookies.Click += async (s, e) => await SwitchModuleAsync(1);

            modulePanel.Controls.AddRange(new Control[] { btnTabTop20, btnTabRookies });

            filterPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = UiScale.P(6, 4, 6, 4),
                BackColor = AppTheme.SubPanelBg,
                WrapContents = true
            };

            chkOnlyNew = new CheckBox { Text = "未看", Checked = true, AutoSize = true, Font = fontCompact, Margin = UiScale.P(0, 3, 7, 2) };
            chkOnlyNew.CheckedChanged += async (s, e) =>
            {
                RefreshGrid();
                if (!chkOnlyNew.Checked && chkOnlyJable.Checked && !isRunning)
                {
                    await VerifyPendingItemsAsync();
                }
            };

            chkOnlyJable = new CheckBox { Text = "已收录", Checked = config.onlyJableMatched, AutoSize = true, Font = fontCompact, Margin = UiScale.P(0, 3, 7, 2) };
            chkOnlyJable.CheckedChanged += (s, e) =>
            {
                config.onlyJableMatched = chkOnlyJable.Checked;
                Storage.SaveConfig(config);
                RefreshGrid();
            };

            chkOnlySub = new CheckBox { Text = "中字", Checked = config.onlyChineseSub, AutoSize = true, Font = fontCompact, Margin = UiScale.P(0, 3, 7, 2) };
            chkOnlySub.CheckedChanged += (s, e) =>
            {
                config.onlyChineseSub = chkOnlySub.Checked;
                Storage.SaveConfig(config);
                RefreshGrid();
            };

            chkOnlyFav = new CheckBox { Text = "收藏", Checked = false, AutoSize = true, Font = fontCompact, Margin = UiScale.P(0, 3, 7, 2) };
            chkOnlyFav.CheckedChanged += (s, e) => RefreshGrid();

            chkUpcoming = new CheckBox { Text = "预约", Checked = config.includeUpcoming, AutoSize = true, Font = fontCompact, Margin = UiScale.P(0, 3, 7, 2) };
            chkUpcoming.CheckedChanged += (s, e) => { config.includeUpcoming = chkUpcoming.Checked; Storage.SaveConfig(config); };

            lblSort = new Label { Text = "排序:", AutoSize = true, Font = fontCompact, Margin = UiScale.P(0, 4, 2, 2) };
            cboSort = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = UiScale.S(84),
                Font = fontCompact,
                Margin = UiScale.P(0, 1, 6, 1)
            };
            cboSort.Items.AddRange(new object[] { "默认推荐", "Jable最新", "女优排名", "中字优先" });
            cboSort.SelectedIndex = config.sortMode == "date" ? 1 : config.sortMode == "rank" ? 2 : config.sortMode == "sub" ? 3 : 0;
            cboSort.SelectedIndexChanged += (s, e) =>
            {
                config.sortMode = cboSort.SelectedIndex == 1 ? "date" : cboSort.SelectedIndex == 2 ? "rank" : cboSort.SelectedIndex == 3 ? "sub" : "default";
                Storage.SaveConfig(config);
                RefreshGrid();
            };

            lblMaxAge = new Label { Text = "时间:", AutoSize = true, Font = fontCompact, Margin = UiScale.P(0, 4, 2, 2) };
            cboMaxAge = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = UiScale.S(68),
                Font = fontCompact,
                Margin = UiScale.P(0, 1, 6, 1)
            };
            cboMaxAge.Items.AddRange(new object[] { "1年内", "近半年", "近3个月", "全部" });
            cboMaxAge.SelectedIndex = config.maxAgeDays == 0 ? 3 : (config.maxAgeDays <= 95 ? 2 : (config.maxAgeDays <= 200 ? 1 : 0));
            cboMaxAge.SelectedIndexChanged += (s, e) =>
            {
                config.maxAgeDays = cboMaxAge.SelectedIndex == 3 ? 0 : (cboMaxAge.SelectedIndex == 2 ? 90 : (cboMaxAge.SelectedIndex == 1 ? 185 : 360));
                Storage.SaveConfig(config);
                RefreshGrid();
            };

            lblSearch = new Label { Text = "筛选:", AutoSize = true, Font = fontCompact, Margin = UiScale.P(0, 4, 2, 2) };
            txtFilter = new TextBox { Width = UiScale.S(105), Font = fontCompact, Margin = UiScale.P(0, 1, 0, 1) };
            txtFilter.TextChanged += (s, e) => RefreshGrid();

            filterPanel.Controls.AddRange(new Control[]
            {
                chkOnlyNew, chkOnlyJable, chkOnlySub, chkOnlyFav, chkUpcoming, lblMaxAge, cboMaxAge, lblSort, cboSort, lblSearch, txtFilter
            });

            grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = AppTheme.SurfaceBg,
                BorderStyle = BorderStyle.None,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                GridColor = AppTheme.GridLine,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                ReadOnly = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight = UiScale.S(32),
                AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = AppTheme.AltRowBg,
                    Padding = UiScale.P(4, 3, 4, 3)
                }
            };
            grid.RowTemplate.Height = UiScale.S(32);
            grid.DefaultCellStyle = new DataGridViewCellStyle
            {
                Font = fontCompact,
                BackColor = AppTheme.SurfaceBg,
                ForeColor = AppTheme.TextBody,
                SelectionBackColor = AppTheme.GridSelBg,
                SelectionForeColor = AppTheme.GridSelFg,
                Padding = UiScale.P(4, 3, 4, 3),
                Alignment = DataGridViewContentAlignment.MiddleLeft
            };
            grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = AppTheme.GridHeaderBg,
                ForeColor = AppTheme.GridHeaderFg,
                Font = fontCompactBold,
                Padding = UiScale.P(4, 3, 4, 3),
                Alignment = DataGridViewContentAlignment.MiddleLeft
            };
            grid.EnableHeadersVisualStyles = false;

            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "NewTag", HeaderText = "状态", FillWeight = 22 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Actress", HeaderText = "女优", FillWeight = 30 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Code", HeaderText = "番号", FillWeight = 25 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "JableDate", HeaderText = "Jable发布", FillWeight = 23 });

            grid.CellDoubleClick += (s, e) =>
            {
                if (e.RowIndex < 0) return;
                var it = grid.Rows[e.RowIndex].Tag as VideoItem;
                if (it != null) OpenUrl(it.JableUrl);
            };
            grid.SelectionChanged += (s, e) => UpdateDetailPanel();

            BuildGridContextMenu();
            grid.ContextMenuStrip = gridContextMenu;

            mainSplit = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                BackColor = AppTheme.GridLine,
                SplitterWidth = UiScale.S(4)
            };
            mainSplit.Panel1.BackColor = AppTheme.SurfaceBg;
            mainSplit.Panel2.BackColor = AppTheme.WindowBg;
            mainSplit.Panel1.Controls.Add(grid);
            mainSplit.Panel1.Controls.Add(filterPanel);
            mainSplit.Panel1.Controls.Add(modulePanel);

            detailPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = AppTheme.WindowBg,
                Padding = UiScale.P(10, 6, 10, 6)
            };

            coverFrame = new Panel
            {
                Dock = DockStyle.Top,
                Height = UiScale.S(360),
                Margin = Padding.Empty,
                Padding = new Padding(1),
                BackColor = AppTheme.Border
            };
            detailPanel.Resize += (s, e) => UpdateCoverFrameHeight();
            picDetailCover = new PictureBox
            {
                Dock = DockStyle.Fill,
                BackColor = AppTheme.CoverBg,
                SizeMode = PictureBoxSizeMode.Zoom,
                Cursor = Cursors.Hand
            };
            lblCoverHint = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.Transparent,
                ForeColor = AppTheme.TextMuted,
                Font = fontBase,
                Text = "封面预览（选中左侧任意影片加载高清封面）"
            };
            picDetailCover.Controls.Add(lblCoverHint);
            picDetailCover.Click += (s, e) => OnCoverClicked();
            lblCoverHint.Click += (s, e) => OnCoverClicked();
            coverFrame.Controls.Add(picDetailCover);

            detailInfoHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = UiScale.S(52),
                Padding = UiScale.P(0, 4, 0, 2),
                BackColor = Color.Transparent
            };

            lblDetailHeader = new Label
            {
                Dock = DockStyle.Top,
                Height = UiScale.S(28),
                TextAlign = ContentAlignment.MiddleLeft,
                Font = fontHeader,
                ForeColor = AppTheme.TextPrimary,
                AutoEllipsis = true,
                Text = "点击左侧列表任意影片查看详情"
            };

            lblDetailMeta = new Label
            {
                Dock = DockStyle.Bottom,
                Height = UiScale.S(18),
                TextAlign = ContentAlignment.MiddleLeft,
                Font = fontMeta,
                ForeColor = AppTheme.TextMuted,
                AutoEllipsis = true,
                Text = ""
            };
            detailInfoHeader.Controls.Add(lblDetailHeader);
            detailInfoHeader.Controls.Add(lblDetailMeta);

            detailActionBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = UiScale.Sz(0, 38),
                Padding = UiScale.P(0, 5, 0, 0),
                BackColor = Color.Transparent,
                WrapContents = true
            };
            detailActionBar.SizeChanged += (s, e) => UpdateCoverFrameHeight();

            btnDetailPlay = MakeButton("▶ Jable 播放", AppTheme.AccentPrimary, Color.White);
            btnDetailPlay.MinimumSize = UiScale.Sz(0, 30);
            btnDetailPlay.Padding = UiScale.P(14, 3, 14, 3);
            btnDetailPlay.Margin = UiScale.P(0, 0, 6, 2);
            btnDetailPlay.Font = fontTabBold;
            btnDetailPlay.Enabled = false;
            btnDetailPlay.Click += (s, e) => { var it = SelectedItem(); if (it != null) OpenUrl(it.JableUrl); };

            btnDetailFav = MakeButton("☆ 收藏", AppTheme.BtnCardBg, AppTheme.TextBody);
            btnDetailFav.MinimumSize = UiScale.Sz(0, 30);
            btnDetailFav.Padding = UiScale.P(10, 3, 10, 3);
            btnDetailFav.Margin = UiScale.P(0, 0, 6, 2);
            btnDetailFav.FlatAppearance.BorderSize = 1;
            btnDetailFav.Enabled = false;
            btnDetailFav.Click += (s, e) => ToggleFavoriteForItem(SelectedItem());

            btnDetailSeen = MakeButton("标为已看", AppTheme.BtnCardBg, AppTheme.TextBody);
            btnDetailSeen.MinimumSize = UiScale.Sz(0, 30);
            btnDetailSeen.Padding = UiScale.P(10, 3, 10, 3);
            btnDetailSeen.Margin = UiScale.P(0, 0, 6, 2);
            btnDetailSeen.FlatAppearance.BorderSize = 1;
            btnDetailSeen.Enabled = false;
            btnDetailSeen.Click += (s, e) => ToggleSeenForItem(SelectedItem());

            btnAddRookie = MakeButton("+ 加入追踪", AppTheme.AccentGreen, Color.White);
            btnAddRookie.MinimumSize = UiScale.Sz(0, 30);
            btnAddRookie.Padding = UiScale.P(10, 3, 10, 3);
            btnAddRookie.Margin = UiScale.P(0, 0, 6, 2);
            btnAddRookie.Visible = false;
            btnAddRookie.Click += (s, e) => AddSelectedRookieToWatchlist();

            btnToggleLang = MakeButton("日文原文", AppTheme.BtnCardBg, AppTheme.TextBody);
            btnToggleLang.MinimumSize = UiScale.Sz(0, 30);
            btnToggleLang.Padding = UiScale.P(10, 3, 10, 3);
            btnToggleLang.Margin = UiScale.P(0, 0, 6, 2);
            btnToggleLang.FlatAppearance.BorderSize = 1;
            btnToggleLang.Click += (s, e) =>
            {
                showOriginalJp = !showOriginalJp;
                btnToggleLang.Text = showOriginalJp ? "中文译文" : "日文原文";
                UpdateDetailPanel();
            };

            btnDetailCopyCode = MakeButton("复制番号", AppTheme.BtnCardBg, AppTheme.TextBody);
            btnDetailCopyCode.MinimumSize = UiScale.Sz(0, 30);
            btnDetailCopyCode.Padding = UiScale.P(10, 3, 10, 3);
            btnDetailCopyCode.Margin = Padding.Empty;
            btnDetailCopyCode.FlatAppearance.BorderSize = 1;
            btnDetailCopyCode.Enabled = false;
            btnDetailCopyCode.Click += (s, e) =>
            {
                var it = SelectedItem();
                if (it != null && !string.IsNullOrWhiteSpace(it.Code))
                {
                    Clipboard.SetText(it.Code);
                    UpdateStatus("已复制番号：" + it.Code);
                }
            };

            detailActionBar.Controls.AddRange(new Control[]
            {
                btnDetailPlay, btnDetailFav, btnDetailSeen, btnAddRookie, btnToggleLang, btnDetailCopyCode
            });

            txtDetailIntro = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = AppTheme.InputBg,
                ForeColor = AppTheme.TextBody,
                Font = fontIntro,
                Text = "选中左侧任意影片后，这里会展示高清封面、中文简介与一键播放按钮。"
            };

            detailPanel.Controls.Add(txtDetailIntro);
            detailPanel.Controls.Add(detailInfoHeader);
            detailPanel.Controls.Add(coverFrame);
            detailPanel.Controls.Add(detailActionBar);
            mainSplit.Panel2.Controls.Add(detailPanel);

            bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = UiScale.S(38), BackColor = AppTheme.SurfaceBg, Padding = UiScale.P(12, 6, 12, 6) };
            progressBar = new ProgressBar { Dock = DockStyle.Right, Width = UiScale.S(165), Style = ProgressBarStyle.Continuous };
            statusTip = new ToolTip { AutomaticDelay = 200, AutoPopDelay = 12000 };
            statusTip.SetToolTip(picDetailCover, "点击查看大图封面");
            lblStatus = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Cursor = Cursors.Hand,
                Font = fontCompact,
                ForeColor = AppTheme.TextMuted
            };
            lblStatus.Click += async (s, e) => await OpenSearchEngineDialogAsync();
            bottomPanel.Controls.Add(lblStatus);
            bottomPanel.Controls.Add(progressBar);

            Controls.Add(mainSplit);
            Controls.Add(topPanel);
            Controls.Add(bottomPanel);
            UpdateModuleTabStyles();
        }

        void BuildToolsMenu()
        {
            toolsMenu = new ContextMenuStrip { Font = fontMenu };
            toolsMenu.Items.Add("索引引擎与缓存诊断...", null, async (s, e) => await OpenSearchEngineDialogAsync());
            toolsMenu.Items.Add("打开 HTML 网页报告", null, (s, e) => OpenHtmlReport());
            toolsMenu.Items.Add(new ToolStripSeparator());
            toolsMenu.Items.Add("导出名单 (兼容安卓)...", null, (s, e) => AppDialogs.HandleExportWatchlist(this, watchlist));
            toolsMenu.Items.Add("导入名单 (合并/覆盖)...", null, (s, e) =>
            {
                if (isRunning) { MessageBox.Show(this, "请等待当前扫描完成后再导入名单。", "提示"); return; }
                WatchlistData updated;
                if (AppDialogs.HandleImportWatchlist(this, watchlist, out updated))
                {
                    watchlist = updated;
                    SyncWatchlistFlagsToLoadedItems();
                    RefreshGrid();
                    UpdateStatus(string.Format("已导入名单：当前 {0} 位女优，{1} 条已看，{2} 条收藏。",
                        watchlist.top20.Count, watchlist.seenVideoCodes.Count, watchlist.favoriteCodes.Count));
                }
            });
            toolsMenu.Items.Add("已看记录管理 (撤销/清空)...", null, (s, e) =>
            {
                if (AppDialogs.ShowSeenHistoryDialog(this, watchlist))
                {
                    SyncWatchlistFlagsToLoadedItems();
                    RefreshGrid();
                    UpdateStatus(string.Format("已更新已看去重记录：当前共 {0} 个已看番号。", watchlist.seenVideoCodes.Count));
                }
            });
            toolsMenu.Items.Add(new ToolStripSeparator());
            toolsMenu.Items.Add("自定义浏览器设置...", null, (s, e) => AppDialogs.ShowBrowserSettingsDialog(this, config));
            toolsMenu.Items.Add("本机每天 20:00 定时任务...", null, async (s, e) => await ToggleWindowsScheduleAsync());
            toolsMenu.Items.Add(new ToolStripSeparator());

            var miTheme = new ToolStripMenuItem("主题外观");
            miThemeSystem = new ToolStripMenuItem("跟随系统", null, (s, e) => ChangeThemeMode("system"));
            miThemeLight = new ToolStripMenuItem("浅色模式", null, (s, e) => ChangeThemeMode("light"));
            miThemeDark = new ToolStripMenuItem("深色模式", null, (s, e) => ChangeThemeMode("dark"));
            miTheme.DropDownItems.AddRange(new ToolStripItem[] { miThemeSystem, miThemeLight, miThemeDark });
            toolsMenu.Items.Add(miTheme);
            UpdateThemeMenuChecks();
        }

        void BuildGridContextMenu()
        {
            gridContextMenu = new ContextMenuStrip { Font = fontMenu };
            gridContextMenu.Items.Add("▶ 在浏览器打开 Jable 观看", null, (s, e) => { var it = SelectedItem(); if (it != null) OpenUrl(it.JableUrl); });
            gridContextMenu.Items.Add("打开 DMM / AV-Wiki 详情页", null, (s, e) => { var it = SelectedItem(); if (it != null) OpenUrl(it.DetailUrl); });
            gridContextMenu.Items.Add(new ToolStripSeparator());
            miCtxFav = new ToolStripMenuItem("★ 收藏此影片", null, (s, e) => ToggleFavoriteForItem(SelectedItem()));
            miCtxSeen = new ToolStripMenuItem("标记该番号为已看（加入去重）", null, (s, e) => ToggleSeenForItem(SelectedItem()));
            miCtxAddRookie = new ToolStripMenuItem("+ 将该新人女优加入追踪名单", null, (s, e) => AddSelectedRookieToWatchlist());
            gridContextMenu.Items.Add(miCtxFav);
            gridContextMenu.Items.Add(miCtxSeen);
            gridContextMenu.Items.Add(miCtxAddRookie);
            gridContextMenu.Items.Add(new ToolStripSeparator());
            gridContextMenu.Items.Add("复制番号", null, (s, e) => { var it = SelectedItem(); if (it != null) { Clipboard.SetText(it.Code); UpdateStatus("已复制番号：" + it.Code); } });
            gridContextMenu.Items.Add("复制 Jable 链接", null, (s, e) => { var it = SelectedItem(); if (it != null) { Clipboard.SetText(it.JableUrl); UpdateStatus("已复制 Jable 链接"); } });
            gridContextMenu.Items.Add(new ToolStripSeparator());
            gridContextMenu.Items.Add("重新核验 Jable 并重新翻译此影片", null, async (s, e) => await ReverifySelectedAsync());
            gridContextMenu.Items.Add("清除「未收录」缓存并重新扫描", null, async (s, e) =>
            {
                if (isRunning) return;
                VideoCacheStore.ClearUnmatched();
                await RunCheckAsync();
            });

            gridContextMenu.Opening += (s, e) =>
            {
                AppTheme.StyleMenuStrip(gridContextMenu);
                var it = SelectedItem();
                if (it == null) { e.Cancel = true; return; }
                miCtxFav.Text = it.IsFavorite ? "☆ 取消收藏此影片" : "★ 收藏此影片";
                miCtxSeen.Text = it.IsNew ? "标记该番号为已看（加入去重）" : "撤销已看（恢复为未看新片）";
                miCtxAddRookie.Visible = (activeModule == 1 && !string.IsNullOrWhiteSpace(it.ActressName) && it.ActressName != "潜力新人");
            };
        }

        void ChangeThemeMode(string mode)
        {
            config.themeMode = mode;
            Storage.SaveConfig(config);
            AppTheme.SetMode(mode);
            UpdateThemeMenuChecks();
            ApplyTheme();
        }

        void UpdateThemeMenuChecks()
        {
            if (miThemeSystem != null) miThemeSystem.Checked = (AppTheme.ThemeMode == "system");
            if (miThemeLight != null) miThemeLight.Checked = (AppTheme.ThemeMode == "light");
            if (miThemeDark != null) miThemeDark.Checked = (AppTheme.ThemeMode == "dark");
        }

        void ApplyTheme()
        {
            BackColor = AppTheme.WindowBg;
            ForeColor = AppTheme.TextPrimary;
            if (topPanel != null) topPanel.BackColor = AppTheme.SurfaceBg;
            if (modulePanel != null) modulePanel.BackColor = AppTheme.WindowBg;
            if (filterPanel != null) filterPanel.BackColor = AppTheme.SubPanelBg;
            if (bottomPanel != null) bottomPanel.BackColor = AppTheme.SurfaceBg;
            if (mainSplit != null)
            {
                mainSplit.BackColor = AppTheme.GridLine;
                mainSplit.Panel1.BackColor = AppTheme.SurfaceBg;
                mainSplit.Panel2.BackColor = AppTheme.WindowBg;
            }
            if (detailPanel != null) detailPanel.BackColor = AppTheme.WindowBg;
            if (coverFrame != null) coverFrame.BackColor = AppTheme.Border;
            if (picDetailCover != null) picDetailCover.BackColor = AppTheme.CoverBg;
            if (lblCoverHint != null) lblCoverHint.ForeColor = AppTheme.TextMuted;
            if (lblDetailHeader != null) lblDetailHeader.ForeColor = AppTheme.TextPrimary;
            if (lblDetailMeta != null) lblDetailMeta.ForeColor = AppTheme.TextMuted;
            if (lblStatus != null) lblStatus.ForeColor = AppTheme.TextMuted;
            if (lblSearch != null) lblSearch.ForeColor = AppTheme.TextBody;
            if (lblSort != null) lblSort.ForeColor = AppTheme.TextBody;
            if (lblMaxAge != null) lblMaxAge.ForeColor = AppTheme.TextBody;
            if (chkOnlyNew != null) chkOnlyNew.ForeColor = AppTheme.TextBody;
            if (chkOnlyJable != null) chkOnlyJable.ForeColor = AppTheme.CodeAccentFg;
            if (chkOnlySub != null) chkOnlySub.ForeColor = AppTheme.BadgeSubFg;
            if (chkOnlyFav != null) chkOnlyFav.ForeColor = AppTheme.AccentGoldFg;
            if (chkUpcoming != null) chkUpcoming.ForeColor = AppTheme.TextBody;
            if (txtFilter != null)
            {
                txtFilter.BackColor = AppTheme.InputBg;
                txtFilter.ForeColor = AppTheme.TextPrimary;
            }
            if (cboSort != null)
            {
                cboSort.BackColor = AppTheme.InputBg;
                cboSort.ForeColor = AppTheme.TextPrimary;
            }
            if (cboMaxAge != null)
            {
                cboMaxAge.BackColor = AppTheme.InputBg;
                cboMaxAge.ForeColor = AppTheme.TextPrimary;
            }
            if (txtDetailIntro != null)
            {
                txtDetailIntro.BackColor = AppTheme.InputBg;
                txtDetailIntro.ForeColor = AppTheme.TextBody;
            }

            if (btnCheck != null)
            {
                btnCheck.BackColor = isRunning ? AppTheme.AccentDanger : AppTheme.AccentPrimary;
                btnCheck.ForeColor = Color.White;
            }
            if (btnMarkSeen != null) { btnMarkSeen.BackColor = AppTheme.AccentGreen; btnMarkSeen.ForeColor = Color.White; }
            if (btnDetailPlay != null) { btnDetailPlay.BackColor = AppTheme.AccentPrimary; btnDetailPlay.ForeColor = Color.White; }
            if (btnAddRookie != null) { btnAddRookie.BackColor = AppTheme.AccentGreen; btnAddRookie.ForeColor = Color.White; }

            foreach (var b in new[] { btnPush, btnEditList, btnUpdate, btnTools })
            {
                if (b == null) continue;
                b.BackColor = AppTheme.BtnNeutralBg;
                b.ForeColor = AppTheme.BtnNeutralFg;
                b.FlatAppearance.BorderColor = AppTheme.Border;
                b.FlatAppearance.BorderSize = 1;
            }
            foreach (var b in new[] { btnDetailFav, btnDetailSeen, btnToggleLang, btnDetailCopyCode })
            {
                if (b == null) continue;
                b.BackColor = AppTheme.BtnCardBg;
                b.ForeColor = AppTheme.TextBody;
                b.FlatAppearance.BorderColor = AppTheme.Border;
                b.FlatAppearance.BorderSize = 1;
            }

            if (grid != null)
            {
                grid.BackgroundColor = AppTheme.SurfaceBg;
                grid.GridColor = AppTheme.GridLine;
                grid.DefaultCellStyle.BackColor = AppTheme.SurfaceBg;
                grid.DefaultCellStyle.ForeColor = AppTheme.TextBody;
                grid.DefaultCellStyle.SelectionBackColor = AppTheme.GridSelBg;
                grid.DefaultCellStyle.SelectionForeColor = AppTheme.GridSelFg;
                grid.AlternatingRowsDefaultCellStyle.BackColor = AppTheme.AltRowBg;
                grid.AlternatingRowsDefaultCellStyle.ForeColor = AppTheme.TextBody;
                grid.ColumnHeadersDefaultCellStyle.BackColor = AppTheme.GridHeaderBg;
                grid.ColumnHeadersDefaultCellStyle.ForeColor = AppTheme.GridHeaderFg;
            }

            AppTheme.StyleMenuStrip(gridContextMenu);
            AppTheme.StyleMenuStrip(toolsMenu);
            UpdateModuleTabStyles();
            UpdateThemeMenuChecks();
            AppTheme.ApplyTitleBar(this);
            if (grid != null && grid.Rows.Count > 0) RefreshGrid();
        }

        void UpdateModuleTabStyles()
        {
            if (btnTabTop20 == null || btnTabRookies == null) return;
            bool isRookie = activeModule == 1;
            btnTabTop20.BackColor = isRookie ? AppTheme.BtnCardBg : AppTheme.AccentPrimary;
            btnTabTop20.ForeColor = isRookie ? AppTheme.TextBody : Color.White;
            btnTabTop20.FlatAppearance.BorderColor = AppTheme.Border;
            btnTabTop20.FlatAppearance.BorderSize = isRookie ? 1 : 0;

            btnTabRookies.BackColor = isRookie ? AppTheme.AccentGreen : AppTheme.BtnCardBg;
            btnTabRookies.ForeColor = isRookie ? Color.White : AppTheme.TextBody;
            btnTabRookies.FlatAppearance.BorderColor = AppTheme.Border;
            btnTabRookies.FlatAppearance.BorderSize = isRookie ? 0 : 1;
        }

        async Task SwitchModuleAsync(int moduleIdx)
        {
            if (moduleIdx == activeModule) return;
            if (isRunning)
            {
                MessageBox.Show(this, "当前正在扫描中，请等待完成或点击「停止扫描」后再切换模块。", "提示");
                return;
            }
            activeModule = moduleIdx;
            allItems = activeModule == 1 ? rookieItems : top20Items;
            UpdateModuleTabStyles();
            RefreshGrid();
            UpdateMarkSeenButtonState();

            if (activeModule == 1 && !rookieLoaded)
            {
                await RunCheckAsync();
            }
            else
            {
                string modName = activeModule == 1 ? "强力新晋法师" : "顶级施法材料";
                var visibleNew = allItems.Where(x => x.IsNew && (!chkOnlyJable.Checked || x.JableMatched)).ToList();
                UpdateStatus(string.Format("已切换至「{0}」：共 {1} 部（未看 {2} 部）。", modName, allItems.Count, visibleNew.Count));
            }
        }

        void UpdateMarkSeenButtonState()
        {
            var visibleNew = allItems.Where(x => x.IsNew && (!chkOnlyJable.Checked || x.JableMatched) && (!chkOnlySub.Checked || x.HasChineseSub)).ToList();
            if (btnMarkSeen != null) btnMarkSeen.Enabled = !isRunning && visibleNew.Count > 0;
        }

        void SyncWatchlistFlagsToLoadedItems()
        {
            var seenSet = new HashSet<string>(watchlist.seenVideoCodes ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            var favSet = new HashSet<string>(watchlist.favoriteCodes ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (var list in new[] { top20Items, rookieItems })
            {
                foreach (var it in list)
                {
                    it.IsNew = !seenSet.Contains(it.Code);
                    it.IsFavorite = favSet.Contains(it.Code);
                }
            }
            UpdateMarkSeenButtonState();
        }

        void ToggleFavoriteForItem(VideoItem it)
        {
            if (it == null || string.IsNullOrWhiteSpace(it.Code)) return;
            if (watchlist.favoriteCodes == null) watchlist.favoriteCodes = new List<string>();

            if (it.IsFavorite)
            {
                watchlist.favoriteCodes.RemoveAll(c => string.Equals(c, it.Code, StringComparison.OrdinalIgnoreCase));
                it.IsFavorite = false;
                UpdateStatus("已取消收藏：" + it.Code);
            }
            else
            {
                if (!watchlist.favoriteCodes.Contains(it.Code, StringComparer.OrdinalIgnoreCase))
                    watchlist.favoriteCodes.Add(it.Code);
                it.IsFavorite = true;
                UpdateStatus("★ 已收藏影片：" + it.Code + "（筛选栏勾选「收藏」可随时查看）");
            }
            Storage.SaveWatchlist(watchlist);
            SyncWatchlistFlagsToLoadedItems();
            RefreshGrid();
        }

        void ToggleSeenForItem(VideoItem it)
        {
            if (it == null || string.IsNullOrWhiteSpace(it.Code)) return;
            if (watchlist.seenVideoCodes == null) watchlist.seenVideoCodes = new List<string>();

            if (it.IsNew)
            {
                if (!watchlist.seenVideoCodes.Contains(it.Code, StringComparer.OrdinalIgnoreCase))
                    watchlist.seenVideoCodes.Add(it.Code);
                it.IsNew = false;
                UpdateStatus("已将 " + it.Code + " 标为已看（加入去重列表）。");
            }
            else
            {
                watchlist.seenVideoCodes.RemoveAll(c => string.Equals(c, it.Code, StringComparison.OrdinalIgnoreCase));
                it.IsNew = true;
                UpdateStatus("已撤销 " + it.Code + " 的已看状态（恢复为未看新片）。");
            }
            Storage.SaveWatchlist(watchlist);
            SyncWatchlistFlagsToLoadedItems();
            RefreshGrid();
        }

        void AddSelectedRookieToWatchlist()
        {
            var it = SelectedItem();
            if (it == null || string.IsNullOrWhiteSpace(it.ActressName) || it.ActressName == "潜力新人")
            {
                MessageBox.Show(this, "该条目未解析出明确的新人女优姓名，无法直接加入追踪。", "提示");
                return;
            }
            string cn = it.ActressName.Trim();
            string jp = string.IsNullOrWhiteSpace(it.ActressJpName) ? cn : it.ActressJpName.Trim();

            // Check local suggester db for a clean CN/JP pair if available
            var localMatch = ActressSuggester.SearchLocal(jp, 1);
            if (localMatch.Count > 0 && (string.Equals(localMatch[0].JpName, jp, StringComparison.OrdinalIgnoreCase) || string.Equals(localMatch[0].CnName, cn, StringComparison.OrdinalIgnoreCase)))
            {
                cn = localMatch[0].CnName;
                jp = localMatch[0].JpName;
            }

            watchlist = Storage.LoadWatchlist();
            bool exists = watchlist.top20.Any(a =>
                string.Equals(a.jpName, jp, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a.name, cn, StringComparison.OrdinalIgnoreCase));
            if (exists)
            {
                MessageBox.Show(this, string.Format("「{0}」({1}) 已经在您的追踪名单中啦！", cn, jp), "已在名单中");
                return;
            }

            watchlist.top20.Add(new ActressInfo
            {
                rank = watchlist.top20.Count + 1,
                name = cn,
                jpName = jp,
                modelUrl = "-"
            });
            Storage.SaveWatchlist(watchlist);
            UpdateStatus(string.Format("✓ 已将新人女优「{0}」({1}) 加入「顶级施法材料」追踪名单（当前共 {2} 人）！", cn, jp, watchlist.top20.Count));
            MessageBox.Show(this, string.Format("已成功将「{0}」({1}) 加入追踪名单！\n切回「★ 顶级施法材料」点击扫描即可追踪她的新片。", cn, jp), "加入追踪成功");
        }

        static string NormalizeForDedupe(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            return Regex.Replace(s.ToLowerInvariant(), @"[\s\p{P}\p{S}【】「」『』《》·｜|]+", "");
        }

        static string CleanAndDedupeIntro(string rawIntro, string headerTitle, string code)
        {
            if (string.IsNullOrWhiteSpace(rawIntro)) return "";
            string text = rawIntro.Replace("\r\n", "\n").Replace("\r", "\n").Trim();
            text = Regex.Replace(text, @"^【[^】\n]*(?:厂商|时长|版本)[：:][^】\n]*】\s*\n?", "", RegexOptions.IgnoreCase).Trim();

            string normTitle = NormalizeForDedupe(headerTitle);
            string normCode = NormalizeForDedupe(code);
            var lines = text.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var kept = new List<string>();
            var seenNorms = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(normTitle)) seenNorms.Add(normTitle);

            foreach (var rawLine in lines)
            {
                string line = rawLine.Trim();
                if (string.IsNullOrEmpty(line)) continue;
                string normLine = NormalizeForDedupe(line);
                if (string.IsNullOrEmpty(normLine)) continue;
                if (!string.IsNullOrEmpty(normCode) && normLine == normCode) continue;

                if (!string.IsNullOrEmpty(normTitle) && normTitle.Length >= 8)
                {
                    if (normLine == normTitle) continue;
                    if (normLine.StartsWith(normTitle) && line.Length > headerTitle.Length + 6)
                    {
                        int idx = line.IndexOf(headerTitle, StringComparison.OrdinalIgnoreCase);
                        if (idx == 0)
                        {
                            line = line.Substring(headerTitle.Length).TrimStart(' ', '：', ':', '-', '—', '。', '！', '!', '，', ',').Trim();
                            normLine = NormalizeForDedupe(line);
                            if (string.IsNullOrEmpty(normLine)) continue;
                        }
                    }
                    else if (normTitle.Contains(normLine) && normLine.Length >= 10)
                    {
                        continue;
                    }
                }

                if (!seenNorms.Add(normLine)) continue;
                kept.Add(line);
            }

            return string.Join("\r\n", kept).Trim();
        }

        void UpdateDetailPanel()
        {
            var it = SelectedItem();
            UpdateDetailCover(it);
            if (it == null)
            {
                btnDetailPlay.Enabled = false;
                btnDetailFav.Enabled = false;
                btnDetailFav.Text = "☆ 收藏";
                btnDetailSeen.Enabled = false;
                btnDetailSeen.Text = "标为已看";
                btnAddRookie.Visible = false;
                if (btnDetailCopyCode != null) btnDetailCopyCode.Enabled = false;
                lblDetailHeader.Text = "点击左侧列表任意影片查看详情";
                if (lblDetailMeta != null) lblDetailMeta.Text = "";
                txtDetailIntro.Text = "选中左侧任意影片后，这里会展示高清封面、中文简介与一键播放按钮。";
                return;
            }

            btnDetailPlay.Enabled = true;
            btnDetailFav.Enabled = true;
            btnDetailFav.Text = it.IsFavorite ? "★ 已收藏" : "☆ 收藏";
            btnDetailFav.ForeColor = it.IsFavorite ? AppTheme.AccentGoldFg : AppTheme.TextBody;

            btnDetailSeen.Enabled = true;
            btnDetailSeen.Text = it.IsNew ? "标为已看" : "撤销已看";

            btnAddRookie.Visible = (activeModule == 1 && !string.IsNullOrWhiteSpace(it.ActressName) && it.ActressName != "潜力新人");

            if (btnDetailCopyCode != null) btnDetailCopyCode.Enabled = true;
            string matchLabel = it.JableMatched
                ? (it.HasChineseSub ? "Jable中字" : "Jable可播")
                : (it.JableMatchState == "error" ? "待核验" : "未收录");

            if (lblDetailMeta != null)
            {
                var metaItems = new List<string>
                {
                    "[" + it.Code + "]",
                    "#" + it.ActressRank + " " + it.ActressName,
                    "Jable发布：" + it.DisplayJablePublished,
                    matchLabel
                };
                if (it.IsFavorite) metaItems.Add("★已收藏");
                if (!string.IsNullOrWhiteSpace(it.Studio)) metaItems.Add(it.Studio);
                if (!string.IsNullOrWhiteSpace(it.Duration)) metaItems.Add(it.Duration);
                lblDetailMeta.Text = string.Join(" · ", metaItems.Where(x => !string.IsNullOrWhiteSpace(x)));
            }

            if (showOriginalJp)
            {
                string jpTitle = !string.IsNullOrWhiteSpace(it.Title) ? it.Title : (it.DisplayTitle ?? "");
                lblDetailHeader.Text = jpTitle;
                string rawJp = !string.IsNullOrWhiteSpace(it.IntroJp) ? it.IntroJp : (it.JableSnippet ?? "");
                string cleanedJp = CleanAndDedupeIntro(rawJp, jpTitle, it.Code);
                txtDetailIntro.Text = !string.IsNullOrWhiteSpace(cleanedJp) ? cleanedJp : "暂无更多日文剧情简介。";
            }
            else
            {
                string zhTitle = !string.IsNullOrWhiteSpace(it.DisplayTitle) ? it.DisplayTitle : (it.Title ?? "");
                lblDetailHeader.Text = zhTitle;
                if (!string.IsNullOrWhiteSpace(it.IntroZh))
                {
                    string cleanedZh = CleanAndDedupeIntro(it.IntroZh, zhTitle, it.Code);
                    txtDetailIntro.Text = !string.IsNullOrWhiteSpace(cleanedZh) ? cleanedZh : "暂无更多中文剧情简介。";
                }
                else if (config.translateToZh && !string.IsNullOrWhiteSpace(it.Code))
                {
                    string fallback = CleanAndDedupeIntro(it.JableSnippet, zhTitle, it.Code);
                    txtDetailIntro.Text = string.IsNullOrWhiteSpace(fallback)
                        ? "正在加载并翻译该影片中文简介..."
                        : ("正在加载并翻译详细简介...\r\n\r\n" + fallback);
                    TriggerOnDemandSynopsis(it);
                }
                else
                {
                    string cleaned = CleanAndDedupeIntro(it.DisplayIntro, zhTitle, it.Code);
                    txtDetailIntro.Text = !string.IsNullOrWhiteSpace(cleaned) ? cleaned : "暂无更多剧情简介。";
                }
            }
        }

        void UpdateDetailCover(VideoItem it)
        {
            if (picDetailCover == null || lblCoverHint == null) return;
            if (it == null)
            {
                coverLoadSeq++;
                currentCoverKey = "";
                currentCoverBytes = null;
                SetDetailCoverBitmap(null, "封面预览");
                return;
            }

            string key = !string.IsNullOrWhiteSpace(it.Code) ? it.Code.Trim().ToUpperInvariant() : (it.CoverUrl ?? "");
            if (string.Equals(currentCoverKey, key, StringComparison.OrdinalIgnoreCase) && picDetailCover.Image != null)
            {
                return;
            }

            currentCoverKey = key;
            currentCoverBytes = null;
            int mySeq = ++coverLoadSeq;

            byte[] cached;
            if (CoverImageCache.TryGetCached(key, out cached))
            {
                var bmp = CoverImageCache.DecodeBitmap(cached);
                if (bmp != null)
                {
                    currentCoverBytes = cached;
                    SetDetailCoverBitmap(bmp, null);
                    return;
                }
            }

            var candidates = CoverImageCache.BuildCandidateUrls(it);
            if (candidates.Count == 0)
            {
                SetDetailCoverBitmap(null, "暂无封面");
                return;
            }

            SetDetailCoverBitmap(null, "封面加载中...");
            Task.Run(() =>
            {
                byte[] bytes;
                Bitmap bmp = CoverImageCache.FetchAndDecodeForVideo(it, key, out bytes);

                if (IsDisposed || !IsHandleCreated)
                {
                    if (bmp != null) bmp.Dispose();
                    return;
                }

                SafeBeginInvoke(() =>
                {
                    if (mySeq != coverLoadSeq)
                    {
                        if (bmp != null) bmp.Dispose();
                        return;
                    }
                    if (bmp != null)
                    {
                        currentCoverBytes = bytes;
                        SetDetailCoverBitmap(bmp, null);
                    }
                    else
                    {
                        SetDetailCoverBitmap(null, "封面加载失败（点击重试）");
                        lblCoverHint.Cursor = Cursors.Hand;
                        picDetailCover.Cursor = Cursors.Hand;
                    }
                });
            });
        }

        void SetDetailCoverBitmap(Bitmap bmp, string hintText)
        {
            var old = picDetailCover.Image;
            picDetailCover.Image = bmp;
            if (old != null && !ReferenceEquals(old, bmp))
            {
                try { old.Dispose(); } catch { }
            }
            if (bmp != null)
            {
                lblCoverHint.Visible = false;
                picDetailCover.Cursor = Cursors.Hand;
            }
            else
            {
                lblCoverHint.Text = hintText ?? "";
                lblCoverHint.Visible = true;
                picDetailCover.Cursor = Cursors.Default;
            }
        }

        void UpdateCoverFrameHeight()
        {
            if (detailPanel == null || coverFrame == null || detailInfoHeader == null || detailActionBar == null) return;
            int availH = detailPanel.ClientSize.Height - detailPanel.Padding.Vertical;
            if (availH <= 0) return;
            int headerH = detailInfoHeader.Height;
            int actionH = Math.Max(UiScale.S(38), detailActionBar.Height);
            int minIntroH = UiScale.S(115);
            int targetCoverH = availH - headerH - actionH - minIntroH;
            int minCoverH = Math.Min(UiScale.S(160), Math.Max(80, availH / 3));
            int clamped = Math.Max(minCoverH, targetCoverH);
            if (coverFrame.Height != clamped)
            {
                coverFrame.Height = clamped;
            }
        }

        void OnCoverClicked()
        {
            if (picDetailCover != null && picDetailCover.Image != null && currentCoverBytes != null && currentCoverBytes.Length > 0)
            {
                ShowCoverLightbox();
                return;
            }
            var it = SelectedItem();
            if (it != null && lblCoverHint != null && lblCoverHint.Text != null && lblCoverHint.Text.IndexOf("失败", StringComparison.Ordinal) >= 0)
            {
                currentCoverKey = "";
                UpdateDetailCover(it);
            }
        }

        void ShowCoverLightbox()
        {
            if (currentCoverBytes == null || currentCoverBytes.Length == 0) return;
            var bmp = CoverImageCache.DecodeBitmap(currentCoverBytes);
            if (bmp == null) return;

            var it = SelectedItem();
            string title = it != null ? string.Format("[{0}] {1}", it.Code, it.DisplayTitle) : "影片封面大图";

            using (bmp)
            using (var dlg = new Form())
            {
                dlg.Text = title;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.BackColor = AppTheme.CoverBg;
                dlg.KeyPreview = true;
                dlg.Size = UiScale.Sz(940, 680);
                dlg.MinimumSize = UiScale.Sz(480, 360);
                AppTheme.ClampFormToScreen(dlg);
                try { dlg.Icon = Icon; } catch { }

                var pb = new PictureBox
                {
                    Dock = DockStyle.Fill,
                    Image = bmp,
                    SizeMode = PictureBoxSizeMode.Zoom,
                    BackColor = AppTheme.CoverBg,
                    Cursor = Cursors.Hand
                };
                pb.Click += (s, e) => dlg.Close();
                dlg.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) dlg.Close(); };
                dlg.Controls.Add(pb);
                dlg.HandleCreated += (s, e) => AppTheme.ApplyTitleBar(dlg);
                dlg.ShowDialog(this);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            CancelRunningScan();
            SaveWindowLayout();
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
            if (scanCts != null)
            {
                try { scanCts.Dispose(); } catch { }
                scanCts = null;
            }
            if (picDetailCover != null && picDetailCover.Image != null)
            {
                try { picDetailCover.Image.Dispose(); picDetailCover.Image = null; } catch { }
            }
            DisposeFont(ref fontBase);
            DisposeFont(ref fontTabBold);
            DisposeFont(ref fontCompact);
            DisposeFont(ref fontCompactBold);
            DisposeFont(ref fontCodeBold);
            DisposeFont(ref fontHeader);
            DisposeFont(ref fontMeta);
            DisposeFont(ref fontIntro);
            DisposeFont(ref fontMenu);
            base.OnFormClosed(e);
        }

        static void DisposeFont(ref Font f)
        {
            if (f != null)
            {
                try { f.Dispose(); } catch { }
                f = null;
            }
        }

        void TriggerOnDemandSynopsis(VideoItem it)
        {
            if (it == null || string.IsNullOrWhiteSpace(it.Code)) return;
            lock (loadingIntroCodes)
            {
                if (!loadingIntroCodes.Add(it.Code)) return;
            }
            Task.Run(() =>
            {
                try
                {
                    VideoEnricher.EnrichAndTranslateSingle(it, false, CancellationToken.None, null);
                    VideoCacheStore.Save();
                }
                finally
                {
                    lock (loadingIntroCodes) loadingIntroCodes.Remove(it.Code);
                }
                SafeBeginInvoke(() =>
                {
                    if (SelectedItem() == it) UpdateDetailPanel();
                });
            });
        }

        void StartBackgroundSynopsisWarmup(List<VideoItem> targets)
        {
            if (targets == null || targets.Count == 0 || !config.translateToZh) return;
            int mySeq = ++bgEnrichSeq;
            var pending = targets.Where(x => string.IsNullOrWhiteSpace(x.IntroZh)).Take(30).ToList();
            if (pending.Count == 0) return;

            Task.Run(() =>
            {
                using (var sem = new SemaphoreSlim(3))
                {
                    var tasks = pending.Select(it => Task.Run(() =>
                    {
                        if (bgEnrichSeq != mySeq || IsDisposed) return;
                        sem.Wait();
                        try
                        {
                            if (bgEnrichSeq != mySeq || IsDisposed) return;
                            VideoEnricher.EnrichAndTranslateSingle(it, false, CancellationToken.None, null);
                            SafeBeginInvoke(() =>
                            {
                                if (bgEnrichSeq != mySeq) return;
                                if (SelectedItem() == it) UpdateDetailPanel();
                            });
                        }
                        finally
                        {
                            sem.Release();
                        }
                    })).ToArray();
                    Task.WaitAll(tasks);
                }
                VideoCacheStore.Save();
            });
        }

        void CancelRunningScan()
        {
            if (scanCts != null && !scanCts.IsCancellationRequested)
            {
                try { scanCts.Cancel(); } catch { }
                UpdateStatus("正在停止当前扫描...");
            }
        }

        void SetScanRunningState(bool running)
        {
            isRunning = running;
            if (btnCheck != null)
            {
                btnCheck.Text = running ? "■ 停止扫描" : "立即扫描";
                btnCheck.BackColor = running ? AppTheme.AccentDanger : AppTheme.AccentPrimary;
                btnCheck.ForeColor = Color.White;
            }
            UpdateMarkSeenButtonState();
        }

        async Task VerifyPendingItemsAsync()
        {
            var pending = allItems.Where(x => x.JableMatchState == "pending").ToList();
            if (pending.Count == 0 || isRunning) return;

            var cts = new CancellationTokenSource();
            scanCts = cts;
            SetScanRunningState(true);
            progressBar.Minimum = 0;
            progressBar.Maximum = 100;
            progressBar.Value = 0;
            UpdateStatus(string.Format("正在补充核验 {0} 部已看历史影片的 Jable 收录状态...", pending.Count));
            try
            {
                var stats = await Task.Run(() => JableMatcher.VerifyAll(
                    pending,
                    config,
                    watchlist,
                    cts.Token,
                    (done, total, label) =>
                    {
                        SafeBeginInvoke(() =>
                        {
                            progressBar.Value = total > 0 ? Math.Min(90, (int)(done * 90.0 / total)) : 90;
                            lblStatus.Text = string.Format("补充核验历史影片 {0}/{1}（{2}）", done, total, label);
                        });
                    },
                    null,
                    false,
                    () => SafeBeginInvoke(() => RefreshGrid())
                ));
                if (!string.IsNullOrWhiteSpace(stats.DiagnosticSummary)) lastProbeDiag = stats.DiagnosticSummary;
                if (!cts.IsCancellationRequested)
                {
                    var newlyMatched = pending.Where(x => x.JableMatched).ToList();
                    if (newlyMatched.Count > 0 && config.translateToZh)
                    {
                        await Task.Run(() => VideoEnricher.BatchTranslateTitles(newlyMatched, cts.Token, null));
                    }
                    progressBar.Value = 100;
                    RefreshGrid();
                    UpdateStatus(string.Format("历史影片补充核验完成（引擎：{0}）：命中 {1} 部，未收录 {2} 部。",
                        stats.ActiveEngine ?? "无", stats.MatchedCount, stats.NotFoundCount));
                    StartBackgroundSynopsisWarmup(newlyMatched);
                }
                else
                {
                    RefreshGrid();
                    UpdateStatus("已停止历史影片补充核验（已核验结果已保留）。");
                }
            }
            finally
            {
                if (ReferenceEquals(scanCts, cts)) scanCts = null;
                cts.Dispose();
                SetScanRunningState(false);
            }
        }

        async Task ReverifySelectedAsync()
        {
            if (isRunning) return;
            var it = SelectedItem();
            if (it == null) return;

            var cts = new CancellationTokenSource();
            scanCts = cts;
            SetScanRunningState(true);
            UpdateStatus("正在重新核验 Jable 索引并翻译 " + it.Code + " ...");
            try
            {
                await Task.Run(() =>
                {
                    JableMatcher.VerifySingle(it, config, watchlist, cts.Token, null);
                    if (config.translateToZh && !cts.IsCancellationRequested)
                    {
                        VideoEnricher.EnrichAndTranslateSingle(it, true, cts.Token, null);
                        VideoCacheStore.Save();
                    }
                });
                RefreshGrid();
                UpdateDetailPanel();
                UpdateStatus(string.Format("已完成 {0} 的重新核验与中文翻译：{1}",
                    it.Code, it.JableMatched ? ("已匹配 " + it.JableUrl) : "暂未在 Jable 公开索引中找到"));
            }
            catch (Exception ex)
            {
                UpdateStatus("重新核验出错：" + ex.Message);
            }
            finally
            {
                if (ReferenceEquals(scanCts, cts)) scanCts = null;
                cts.Dispose();
                SetScanRunningState(false);
            }
        }

        Button MakeButton(string text, Color bg, Color fg)
        {
            var b = new Button
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = UiScale.Sz(0, 34),
                Padding = UiScale.P(12, 4, 12, 4),
                FlatStyle = FlatStyle.Flat,
                BackColor = bg,
                ForeColor = fg,
                Cursor = Cursors.Hand,
                Margin = UiScale.P(0, 0, 8, 4)
            };
            b.FlatAppearance.BorderColor = AppTheme.Border;
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        VideoItem SelectedItem()
        {
            if (grid == null || grid.SelectedRows.Count == 0) return null;
            return grid.SelectedRows[0].Tag as VideoItem;
        }

        void OpenUrl(string url)
        {
            Program.OpenUrlWithBrowser(url, config);
        }

        void UpdateStatus(string text)
        {
            if (InvokeRequired) { SafeBeginInvoke(() => UpdateStatus(text)); return; }
            if (lblStatus != null)
            {
                lblStatus.Text = text;
                if (statusTip != null) statusTip.SetToolTip(lblStatus, text + "\n（点击状态栏可查看搜索引擎与缓存诊断详情）");
            }
        }

        async Task RunCheckAsync()
        {
            if (isRunning) return;
            var cts = new CancellationTokenSource();
            scanCts = cts;
            bgEnrichSeq++;
            SetScanRunningState(true);

            watchlist = Storage.LoadWatchlist();
            config = Storage.LoadConfig();
            config.includeUpcoming = chkUpcoming.Checked;
            config.onlyJableMatched = chkOnlyJable.Checked;
            config.onlyChineseSub = chkOnlySub.Checked;

            bool isRookieMode = activeModule == 1;
            string modLabel = isRookieMode ? "强力新晋法师" : "顶级施法材料";

            var swTotal = Stopwatch.StartNew();
            progressBar.Minimum = 0;
            progressBar.Maximum = 100;
            progressBar.Value = 0;
            UpdateStatus(isRookieMode
                ? "第 1/3 步：正在检索近半年潜力新人与重点新秀（FANZA 出道榜 + DMM 新人）..."
                : string.Format("第 1/3 步：正在并发检索 {0} 位女优近期作品（DMM DVD + FANZA 配信 + AV-Wiki）...", watchlist.top20.Count));

            var errs = new List<string>();
            try
            {
                var fetched = await Task.Run(() => isRookieMode
                    ? Fetcher.FetchRookies(
                        watchlist,
                        config,
                        cts.Token,
                        (done, total, name) =>
                        {
                            SafeBeginInvoke(() =>
                            {
                                int pct = total > 0 ? (int)(done * 45.0 / total) : 45;
                                progressBar.Value = Math.Min(45, pct);
                                lblStatus.Text = string.Format("第 1/3 步：拉取强力新晋法师 {0}/{1}（{2}）", done, total, name);
                            });
                        },
                        msg => { lock (errs) errs.Add(msg); }
                    )
                    : Fetcher.FetchAll(
                        watchlist,
                        config,
                        cts.Token,
                        (done, total, name) =>
                        {
                            SafeBeginInvoke(() =>
                            {
                                int pct = total > 0 ? (int)(done * 45.0 / total) : 45;
                                progressBar.Value = Math.Min(45, pct);
                                lblStatus.Text = string.Format("第 1/3 步：扫描作品 {0}/{1}（已完成 {2}）", done, total, name);
                            });
                        },
                        msg => { lock (errs) errs.Add(msg); }
                    ));

                if (isRookieMode)
                {
                    rookieItems = fetched;
                    rookieLoaded = true;
                }
                else
                {
                    top20Items = fetched;
                }
                allItems = fetched;
                JableMatcher.ApplyCachedDataToAll(allItems);

                var verifyScope = chkOnlyNew.Checked ? allItems.Where(x => x.IsNew).ToList() : allItems;
                var verifyStats = new JableVerifyStats();
                if (verifyScope.Count > 0 && !cts.IsCancellationRequested)
                {
                    UpdateStatus(string.Format("第 2/3 步：[{0}] 正在核验 {1} 部候选影片的 Jable 收录状态...", modLabel, verifyScope.Count));
                    verifyStats = await Task.Run(() => JableMatcher.VerifyAll(
                        verifyScope,
                        config,
                        watchlist,
                        cts.Token,
                        (done, total, label) =>
                        {
                            SafeBeginInvoke(() =>
                            {
                                int pct = 45 + (total > 0 ? (int)(done * 40.0 / total) : 40);
                                progressBar.Value = Math.Min(85, pct);
                                lblStatus.Text = string.Format("第 2/3 步：核验 Jable 收录 {0}/{1}（{2}）", done, total, label);
                            });
                        },
                        msg => { lock (errs) errs.Add(msg); },
                        false,
                        () => SafeBeginInvoke(() => RefreshGrid())
                    ));
                    if (!string.IsNullOrWhiteSpace(verifyStats.DiagnosticSummary))
                        lastProbeDiag = verifyStats.DiagnosticSummary;
                }

                var displayTargets = chkOnlyJable.Checked
                    ? verifyScope.Where(x => x.JableMatched).ToList()
                    : verifyScope;
                if (displayTargets.Count > 0 && config.translateToZh && !cts.IsCancellationRequested)
                {
                    progressBar.Value = 90;
                    UpdateStatus(string.Format("第 3/3 步：[{0}] 正在批量翻译 {1} 部影片中文标题...", modLabel, displayTargets.Count));
                    await Task.Run(() => VideoEnricher.BatchTranslateTitles(displayTargets, cts.Token, msg => { lock (errs) errs.Add(msg); }));
                }

                swTotal.Stop();
                progressBar.Value = cts.IsCancellationRequested ? progressBar.Value : 100;
                RefreshGrid();

                var visibleNew = allItems.Where(x => x.IsNew && (!chkOnlyJable.Checked || x.JableMatched) && JableMatcher.IsWithinMaxAge(x, config.maxAgeDays)).ToList();
                var reportSource = (chkOnlyJable.Checked ? allItems.Where(x => x.JableMatched) : allItems)
                    .Where(x => JableMatcher.IsWithinMaxAge(x, config.maxAgeDays))
                    .ToList();
                if (reportSource.Count > 0)
                {
                    var reportItems = visibleNew.Count > 0 ? visibleNew : reportSource;
                    ReportGenerator.GenerateHtml(reportItems, allItems.Count, Program.ReportPath, modLabel);
                }

                if (cts.IsCancellationRequested)
                {
                    UpdateStatus(string.Format("[{0}] 扫描已手动停止（已耗时 {1:0.0}秒，已保留已核验结果）。", modLabel, swTotal.Elapsed.TotalSeconds));
                }
                else
                {
                    string msgDone = string.Format("[{0}] 完成（{1:0.0}秒，引擎：{2}）：扫描 {3} 部，核验 {4} 部 → Jable 已收录 {5} 部，未收录 {6} 部",
                        modLabel, swTotal.Elapsed.TotalSeconds, verifyStats.ActiveEngine ?? "无", allItems.Count, verifyScope.Count, verifyStats.MatchedCount, verifyStats.NotFoundCount);
                    if (allItems.Count == 0 && errs.Count > 0)
                        msgDone = "未能抓到任何作品（请确认本机已开启可访问 DMM 的系统代理）";
                    else if (verifyStats.ApiFallbackUsed && !string.IsNullOrEmpty(verifyStats.ApiErrorMessage))
                        msgDone += "（API 异常已自动降级，点此查看详情）";
                    else if (verifyStats.ProbeFailedAll && verifyStats.BingRedirectedToCn)
                        msgDone = string.Format("抓到 {0} 部（{1:0.0}秒），检测到 Bing 被直连国内版 cn.bing.com — 点此查看诊断与配置",
                            allItems.Count, swTotal.Elapsed.TotalSeconds);
                    else if (verifyStats.ProbeFailedAll)
                        msgDone = string.Format("抓到 {0} 部（{1:0.0}秒），公开搜索引擎均未返回 jable.tv 索引 — 点此查看诊断",
                            allItems.Count, swTotal.Elapsed.TotalSeconds);
                    UpdateStatus(msgDone);
                    StartBackgroundSynopsisWarmup(displayTargets);
                }
            }
            catch (OperationCanceledException)
            {
                RefreshGrid();
                UpdateStatus("已停止扫描。");
            }
            catch (Exception ex)
            {
                UpdateStatus("检查出错：" + ex.Message);
                MessageBox.Show(this, "检查过程发生错误：\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (ReferenceEquals(scanCts, cts)) scanCts = null;
                cts.Dispose();
                SetScanRunningState(false);
            }
        }

        async Task OpenSearchEngineDialogAsync()
        {
            bool triggerRescan = AppDialogs.ShowSearchEngineAndCacheDialog(this, config, lastProbeDiag);
            if (triggerRescan && !isRunning)
            {
                await RunCheckAsync();
            }
        }

        List<VideoItem> ApplySortOrder(IEnumerable<VideoItem> source)
        {
            string mode = config != null ? (config.sortMode ?? "default") : "default";
            if (mode == "date")
            {
                return source
                    .OrderByDescending(x => JableMatcher.GetJableRecencySortKey(x))
                    .ThenByDescending(x => x.IsNew)
                    .ThenBy(x => x.ActressRank)
                    .ToList();
            }
            if (mode == "rank")
            {
                return source
                    .OrderBy(x => x.ActressRank)
                    .ThenByDescending(x => JableMatcher.GetJableRecencySortKey(x))
                    .ToList();
            }
            if (mode == "sub")
            {
                return source
                    .OrderByDescending(x => x.HasChineseSub)
                    .ThenByDescending(x => x.IsNew)
                    .ThenByDescending(x => JableMatcher.GetJableRecencySortKey(x))
                    .ThenBy(x => x.ActressRank)
                    .ToList();
            }
            return source
                .OrderByDescending(x => x.IsFavorite)
                .ThenByDescending(x => x.IsNew)
                .ThenBy(x => x.ActressRank)
                .ThenByDescending(x => JableMatcher.GetJableRecencySortKey(x))
                .ToList();
        }

        void RefreshGrid()
        {
            // Preserve current selection & scroll position across refreshes
            var prevSelected = SelectedItem();
            string prevCode = prevSelected != null ? prevSelected.Code : null;
            int prevScroll = -1;
            try
            {
                if (grid.Rows.Count > 0 && grid.FirstDisplayedScrollingRowIndex >= 0)
                    prevScroll = grid.FirstDisplayedScrollingRowIndex;
            }
            catch { }

            grid.SuspendLayout();
            grid.Rows.Clear();

            string kw = (txtFilter.Text ?? "").Trim();
            int maxAge = config != null ? config.maxAgeDays : 360;
            var filteredSeq = allItems.Where(it =>
            {
                if (chkOnlyNew.Checked && !it.IsNew) return false;
                if (chkOnlyJable.Checked && !it.JableMatched) return false;
                if (chkOnlySub.Checked && !it.HasChineseSub) return false;
                if (chkOnlyFav.Checked && !it.IsFavorite) return false;
                if (!JableMatcher.IsWithinMaxAge(it, maxAge)) return false;
                if (kw.Length > 0)
                {
                    return (it.ActressName ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                        || (it.Code ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                        || (it.DisplayTitle ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                        || (it.DisplayIntro ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                        || (it.Title ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0;
                }
                return true;
            });

            var sorted = ApplySortOrder(filteredSeq);
            int restoreIdx = -1;

            foreach (var it in sorted)
            {
                string favPrefix = it.IsFavorite ? "♥" : "";
                string tag;
                if (it.JableMatched)
                    tag = favPrefix + (it.IsNew ? "★" : "") + (it.HasChineseSub ? "中字" : "可播");
                else
                    tag = favPrefix + (it.IsNew ? "新" : "旧") + (it.JableMatchState == "error" ? "待核" : "无");

                string pubDate = it.DisplayJablePublished ?? "-";
                if (pubDate.Length == 10 && pubDate[4] == '/' && pubDate[7] == '/')
                    pubDate = pubDate.Substring(2);

                int idx = grid.Rows.Add(tag, it.ActressName, it.Code, pubDate);
                var row = grid.Rows[idx];
                row.Height = UiScale.S(32);
                row.Tag = it;

                if (it.IsNew && it.JableMatched)
                {
                    row.Cells["NewTag"].Style.ForeColor = it.HasChineseSub ? AppTheme.BadgeSubFg : AppTheme.BadgeNewFg;
                    row.Cells["NewTag"].Style.Font = fontCompactBold;
                    row.Cells["Code"].Style.ForeColor = AppTheme.CodeAccentFg;
                    row.Cells["Code"].Style.Font = fontCodeBold;
                }
                else
                {
                    row.DefaultCellStyle.ForeColor = AppTheme.TextMuted;
                    if (it.IsFavorite)
                    {
                        row.Cells["NewTag"].Style.ForeColor = AppTheme.AccentGoldFg;
                        row.Cells["NewTag"].Style.Font = fontCompactBold;
                    }
                }

                if (!string.IsNullOrEmpty(prevCode) && string.Equals(it.Code, prevCode, StringComparison.OrdinalIgnoreCase))
                {
                    restoreIdx = idx;
                }
            }

            if (grid.Rows.Count > 0)
            {
                int targetSel = restoreIdx >= 0 ? restoreIdx : 0;
                grid.ClearSelection();
                grid.Rows[targetSel].Selected = true;
                try
                {
                    if (prevScroll >= 0 && prevScroll < grid.Rows.Count)
                        grid.FirstDisplayedScrollingRowIndex = prevScroll;
                    else if (targetSel > 0)
                        grid.FirstDisplayedScrollingRowIndex = Math.Max(0, targetSel - 3);
                }
                catch { }
            }

            grid.ResumeLayout();
            UpdateMarkSeenButtonState();
            UpdateDetailPanel();
        }

        void MarkAllNewAsSeen()
        {
            var newItems = allItems.Where(x => x.IsNew && (!chkOnlyJable.Checked || x.JableMatched) && (!chkOnlySub.Checked || x.HasChineseSub)).ToList();
            if (newItems.Count == 0) return;
            foreach (var it in newItems)
            {
                if (!watchlist.seenVideoCodes.Contains(it.Code, StringComparer.OrdinalIgnoreCase))
                    watchlist.seenVideoCodes.Add(it.Code);
                it.IsNew = false;
            }
            Storage.SaveWatchlist(watchlist);
            SyncWatchlistFlagsToLoadedItems();
            RefreshGrid();
            UpdateStatus(string.Format("已将 {0} 部当前新片写入 watchlist.json 已看去重列表。", newItems.Count));
        }

        void OpenHtmlReport()
        {
            var baseList = chkOnlyJable.Checked ? allItems.Where(x => x.JableMatched).ToList() : allItems;
            var list = chkOnlyNew.Checked ? baseList.Where(x => x.IsNew).ToList() : baseList;
            if (list.Count == 0) list = baseList;
            string modTitle = activeModule == 1 ? "强力新晋法师" : "顶级施法材料";
            if (list.Count > 0) ReportGenerator.GenerateHtml(list, allItems.Count, Program.ReportPath, modTitle);
            if (System.IO.File.Exists(Program.ReportPath))
                OpenUrl(Program.ReportPath);
            else
                MessageBox.Show(this, "请先点击「立即扫描」后再打开网页报告。", "提示");
        }

        async Task OpenManageActressesDialogAsync()
        {
            if (isRunning)
            {
                MessageBox.Show(this, "正在扫描中，请等待完成或停止扫描后再修改名单。", "提示");
                return;
            }

            watchlist = Storage.LoadWatchlist();
            bool shouldRescan = false;
            using (var dlg = new ManageActressesForm(watchlist))
            {
                var dr = dlg.ShowDialog(this);
                if (dr == DialogResult.OK)
                {
                    watchlist.top20 = dlg.ResultList;
                    Storage.SaveWatchlist(watchlist);
                    UpdateStatus(string.Format("名单已更新：当前追踪 {0} 位女优（历史已去重 {1} 个番号）。", watchlist.top20.Count, watchlist.seenVideoCodes.Count));
                    var ask = MessageBox.Show(this,
                        string.Format("已保存自定义名单（共 {0} 位女优）。是否立即按新名单重新扫描「顶级施法材料」？", watchlist.top20.Count),
                        "名单保存成功",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question);
                    if (ask == DialogResult.Yes) shouldRescan = true;
                }
                else if (dlg.OpenedJsonExternally || Storage.HasExternalWatchlistChange())
                {
                    watchlist = Storage.LoadWatchlist();
                    SyncWatchlistFlagsToLoadedItems();
                    RefreshGrid();
                    UpdateStatus(string.Format("检测到外部编辑了 watchlist.json，已自动重载（共 {0} 位女优）。", watchlist.top20.Count));
                }
            }

            if (shouldRescan)
            {
                // Always switch back to 顶级施法材料 before rescanning the custom actress list
                if (activeModule != 0)
                {
                    activeModule = 0;
                    allItems = top20Items;
                    UpdateModuleTabStyles();
                    RefreshGrid();
                }
                await RunCheckAsync();
            }
        }

        async Task ToggleWindowsScheduleAsync()
        {
            const string taskName = "JableTop20DailyCheck";
            string exePath = Application.ExecutablePath;
            var res = MessageBox.Show(this,
                "是否在当前电脑设置「每天 20:00 自动静默检查」？\n\n" +
                "• 点击「是」：创建 Windows 计划任务（有新片才弹通知/推微信，无新片不打扰）\n" +
                "• 点击「否」：取消/删除本机定时任务\n" +
                "• 点击「取消」：不做改动",
                "本机定时任务设置",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question);
            if (res == DialogResult.Cancel) return;

            bool enable = (res == DialogResult.Yes);
            string args = enable
                ? string.Format("/Create /F /SC DAILY /ST 20:00 /TN \"{0}\" /TR \"\\\"{1}\\\" --silent\"", taskName, exePath)
                : string.Format("/Delete /F /TN \"{0}\"", taskName);

            UpdateStatus(enable ? "正在配置 Windows 计划任务..." : "正在取消 Windows 计划任务...");

            try
            {
                var result = await Task.Run(() =>
                {
                    var psi = new ProcessStartInfo("schtasks.exe", args)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    };
                    using (var p = Process.Start(psi))
                    {
                        // Read stderr concurrently to avoid pipe buffer deadlock
                        var errTask = Task.Run(() => p.StandardError.ReadToEnd());
                        string outTxt = p.StandardOutput.ReadToEnd();
                        string errTxt = errTask.Result;
                        p.WaitForExit(15000);
                        return Tuple.Create(p.ExitCode, (outTxt + "\n" + errTxt).Trim());
                    }
                });

                if (result.Item1 == 0)
                {
                    string okMsg = enable ? "已在本机成功设置每天 20:00 自动静默检查！" : "已取消本机定时任务。";
                    UpdateStatus(okMsg);
                    MessageBox.Show(this, okMsg, "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    UpdateStatus("计划任务操作返回异常。");
                    MessageBox.Show(this, "操作返回异常：\n" + result.Item2, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                UpdateStatus("无法调用 schtasks：" + ex.Message);
                MessageBox.Show(this, "无法调用 schtasks：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
