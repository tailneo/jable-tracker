using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace JableTop20Tracker
{
    static class AppDialogs
    {
        static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024L * 1024L) return string.Format("{0:0.0} KB", bytes / 1024.0);
            return string.Format("{0:0.00} MB", bytes / (1024.0 * 1024.0));
        }

        public static void ShowPushDialog(
            Form owner,
            PushConfig config,
            List<VideoItem> allItems,
            WatchlistData watchlist,
            bool onlyJable,
            string moduleTitle,
            Action onWatchlistChanged)
        {
            using (var fontBase = new Font("Microsoft YaHei UI", 9.5f))
            using (var dlg = new Form())
            {
                dlg.AutoScaleMode = AutoScaleMode.None;
                dlg.Text = "微信推送配置与发送（保存在 push_config.json）";
                dlg.Size = UiScale.Sz(620, 385);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.Font = fontBase;
                dlg.Padding = UiScale.P(18, 16, 18, 16);
                try { dlg.Icon = owner.Icon; } catch { }

                var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 6 };
                tbl.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                var lblCh = new Label { Text = "推送通道：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 8, 10, 10) };
                var cbo = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Margin = UiScale.P(0, 4, 0, 10) };
                cbo.Items.AddRange(new object[]
                {
                    "不启用 (none)",
                    "PushPlus 推送加 (pushplus)",
                    "Server酱 (serverchan)",
                    "企业微信机器人 Webhook (wecom)"
                });
                cbo.SelectedIndex = config.channel == "pushplus" ? 1 : config.channel == "serverchan" ? 2 : config.channel == "wecom" ? 3 : 0;

                var lblKey = new Label { Text = "Token / URL：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 8, 10, 10) };
                var txtKey = new TextBox { Dock = DockStyle.Fill, Text = config.tokenOrUrl ?? "", Margin = UiScale.P(0, 4, 0, 10) };

                var chkAutoSeen = new CheckBox
                {
                    Text = "推送或后台定时通知成功后，自动标记对应新片为「已看」（防重复推送）",
                    AutoSize = true,
                    Checked = config.autoMarkSeen,
                    Margin = UiScale.P(0, 2, 0, 8)
                };

                var lblHelp = new Label
                {
                    Dock = DockStyle.Fill,
                    Tag = "muted",
                    Margin = UiScale.P(0, 4, 0, 8),
                    Text = "PushPlus：填官网扫码获取的 token；Server酱：填 SendKey；\n" +
                           "企业微信：填群机器人完整 Webhook 链接（自动控制 4KB 长度上限）。\n" +
                           "发送时会自动校验接口返回码，失败不会误标记已看。"
                };

                var lblResult = new Label
                {
                    Dock = DockStyle.Fill,
                    AutoSize = true,
                    Tag = "accent",
                    Text = "",
                    Margin = UiScale.P(0, 2, 0, 8)
                };

                var btnRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false };
                var btnSendNow = AppTheme.MakeDialogButton("立即推送当前新片", "green");
                var btnTest = AppTheme.MakeDialogButton("发送测试推送", "card");
                var btnSave = AppTheme.MakeDialogButton("保存配置", "primary");
                var btnClose = AppTheme.MakeDialogButton("关闭", "neutral");
                btnClose.Click += (s, e) => dlg.Close();

                Action applyInputs = () =>
                {
                    config.channel = cbo.SelectedIndex == 1 ? "pushplus" : cbo.SelectedIndex == 2 ? "serverchan" : cbo.SelectedIndex == 3 ? "wecom" : "none";
                    config.tokenOrUrl = (txtKey.Text ?? "").Trim();
                    config.autoMarkSeen = chkAutoSeen.Checked;
                    Storage.SaveConfig(config);
                };

                Action<bool> setBusy = busy =>
                {
                    btnSendNow.Enabled = !busy;
                    btnTest.Enabled = !busy;
                    btnSave.Enabled = !busy;
                    cbo.Enabled = !busy;
                    txtKey.Enabled = !busy;
                };

                btnSave.Click += (s, e) =>
                {
                    applyInputs();
                    lblResult.Text = "✓ 推送配置已保存至 push_config.json";
                };

                btnTest.Click += async (s, e) =>
                {
                    applyInputs();
                    setBusy(true);
                    lblResult.Text = "正在异步发送测试推送，请稍候...";
                    try
                    {
                        var res = await Task.Run(() => Pusher.PushTest(config));
                        lblResult.Text = (res.Success ? "✓ " : "✗ ") + res.Message;
                        MessageBox.Show(dlg,
                            res.Message + (string.IsNullOrWhiteSpace(res.RawResponse) ? "" : ("\n\n接口返回：" + res.RawResponse)),
                            res.Success ? "测试推送成功" : "测试推送失败",
                            MessageBoxButtons.OK,
                            res.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                    }
                    finally
                    {
                        if (!dlg.IsDisposed) setBusy(false);
                    }
                };

                btnSendNow.Click += async (s, e) =>
                {
                    applyInputs();
                    var pool = (onlyJable ? allItems.Where(x => x.JableMatched) : allItems)
                        .Where(x => JableMatcher.IsWithinMaxAge(x, config.maxAgeDays))
                        .ToList();
                    var toSend = pool.Where(x => x.IsNew).ToList();
                    if (toSend.Count == 0) toSend = pool.Take(5).ToList();
                    if (toSend.Count == 0)
                    {
                        MessageBox.Show(dlg, "当前没有符合条件的影片可推送。", "提示");
                        return;
                    }

                    setBusy(true);
                    lblResult.Text = string.Format("正在异步推送 {0} 部影片...", toSend.Count);
                    try
                    {
                        var res = await Task.Run(() => Pusher.Push(config, toSend, moduleTitle));
                        if (res.Success && config.autoMarkSeen && watchlist != null)
                        {
                            int marked = 0;
                            foreach (var it in toSend)
                            {
                                if (it.IsNew)
                                {
                                    if (!watchlist.seenVideoCodes.Contains(it.Code, StringComparer.OrdinalIgnoreCase))
                                        watchlist.seenVideoCodes.Add(it.Code);
                                    it.IsNew = false;
                                    marked++;
                                }
                            }
                            if (marked > 0)
                            {
                                Storage.SaveWatchlist(watchlist);
                                if (onWatchlistChanged != null) onWatchlistChanged();
                            }
                        }
                        lblResult.Text = (res.Success ? "✓ " : "✗ ") + res.Message;
                        MessageBox.Show(dlg,
                            res.Message + (string.IsNullOrWhiteSpace(res.RawResponse) ? "" : ("\n\n接口返回：" + res.RawResponse)),
                            res.Success ? "推送成功" : "推送失败",
                            MessageBoxButtons.OK,
                            res.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                    }
                    finally
                    {
                        if (!dlg.IsDisposed) setBusy(false);
                    }
                };

                btnRow.Controls.Add(btnSendNow);
                btnRow.Controls.Add(btnTest);
                btnRow.Controls.Add(btnSave);
                btnRow.Controls.Add(btnClose);

                tbl.Controls.Add(lblCh, 0, 0);
                tbl.Controls.Add(cbo, 1, 0);
                tbl.Controls.Add(lblKey, 0, 1);
                tbl.Controls.Add(txtKey, 1, 1);
                tbl.Controls.Add(chkAutoSeen, 0, 2);
                tbl.SetColumnSpan(chkAutoSeen, 2);
                tbl.Controls.Add(lblHelp, 0, 3);
                tbl.SetColumnSpan(lblHelp, 2);
                tbl.Controls.Add(lblResult, 0, 4);
                tbl.SetColumnSpan(lblResult, 2);
                tbl.Controls.Add(btnRow, 0, 5);
                tbl.SetColumnSpan(btnRow, 2);

                dlg.Controls.Add(tbl);
                AppTheme.ApplyToForm(dlg);
                dlg.ShowDialog(owner);
            }
        }

        public static bool ShowSearchEngineAndCacheDialog(Form owner, PushConfig config, string lastProbeDiag)
        {
            bool triggerRescan = false;
            using (var fontBase = new Font("Microsoft YaHei UI", 9.5f))
            using (var fontBold = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold))
            using (var fontMono = new Font("Consolas", 9.2f))
            using (var dlg = new Form())
            {
                dlg.AutoScaleMode = AutoScaleMode.None;
                dlg.Text = "Jable 索引引擎、缓存管理与诊断";
                dlg.Size = UiScale.Sz(720, 560);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.Font = fontBase;
                dlg.Padding = UiScale.P(16, 14, 16, 14);
                try { dlg.Icon = owner.Icon; } catch { }

                var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 7 };
                tbl.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                var lblProv = new Label { Text = "首选索引源：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 8, 10, 8) };
                var cbo = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Margin = UiScale.P(0, 4, 0, 8) };
                cbo.Items.AddRange(new object[]
                {
                    "自动免费多引擎 (首选 Yahoo Japan / 自动回退 Bing国际版 & DDG Lite)",
                    "Serper.dev Google 搜索 API（免费 2500 次，异常时自动降级免费引擎）",
                    "Brave Search API（每月免费 2000 次，异常时自动降级免费引擎）"
                });
                cbo.SelectedIndex = string.Equals(config.searchApiProvider, "serper", StringComparison.OrdinalIgnoreCase) ? 1
                    : string.Equals(config.searchApiProvider, "brave", StringComparison.OrdinalIgnoreCase) ? 2 : 0;

                var lblKey = new Label { Text = "API Key（选填）：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 8, 10, 8) };
                var txtKey = new TextBox { Dock = DockStyle.Fill, Text = config.searchApiKey ?? "", Margin = UiScale.P(0, 4, 0, 8) };

                var lblHelp = new Label
                {
                    AutoSize = true,
                    Tag = "muted",
                    Margin = UiScale.P(0, 2, 0, 8),
                    Text = "v1.6.1 已内置 IPv4 优先防污染链路：默认首选 Yahoo Japan（Google 索引），自动回退 Bing 国际版（含 global.bing.com）与 DDG Lite；\n" +
                           "若代理规则将 bing.com 设为直连，Bing 会跳转国内版并被自动跳过；也可填免费 Serper / Brave API（失败自动降级）。"
                };

                // Cache management box
                var cachePanel = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    AutoSize = true,
                    ColumnCount = 1,
                    RowCount = 2,
                    Tag = "subpanel",
                    Padding = UiScale.P(10, 8, 10, 8),
                    Margin = UiScale.P(0, 2, 0, 10)
                };
                var lblCacheInfo = new Label { AutoSize = true, Tag = "primary", Margin = UiScale.P(0, 0, 0, 6) };
                Action refreshCacheStats = () =>
                {
                    int tot, mat, unm, coverCnt;
                    long cacheBytes, coverBytes;
                    VideoCacheStore.GetStats(out tot, out mat, out unm, out cacheBytes);
                    CoverImageCache.GetDiskCacheStats(out coverCnt, out coverBytes);
                    lblCacheInfo.Text = string.Format("本地缓存状态：索引记录 {0} 条（已收录 {1} / 未收录 {2}，{3}） ｜ 磁盘封面 {4} 张（{5}）",
                        tot, mat, unm, FormatBytes(cacheBytes), coverCnt, FormatBytes(coverBytes));
                };
                refreshCacheStats();

                var cacheBtns = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = Padding.Empty };
                var btnClrUnmatched = AppTheme.MakeDialogButton("清除「未收录」缓存", "card");
                btnClrUnmatched.Click += (s, e) =>
                {
                    int n = VideoCacheStore.ClearUnmatched();
                    refreshCacheStats();
                    MessageBox.Show(dlg, string.Format("已清除 {0} 条未收录缓存，下次扫描将重新核验。", n), "缓存已清理");
                };
                var btnClrAllIdx = AppTheme.MakeDialogButton("清空全部索引缓存", "card");
                btnClrAllIdx.Click += (s, e) =>
                {
                    if (MessageBox.Show(dlg, "确定清空所有 Jable 索引与翻译缓存吗？（会重新查询与翻译）", "确认清空", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    {
                        int n = VideoCacheStore.ClearAll();
                        refreshCacheStats();
                        MessageBox.Show(dlg, string.Format("已清空 {0} 条索引缓存。", n), "缓存已清理");
                    }
                };
                var btnClrCovers = AppTheme.MakeDialogButton("清理封面磁盘缓存", "card");
                btnClrCovers.Click += (s, e) =>
                {
                    int n = CoverImageCache.ClearDiskCache();
                    refreshCacheStats();
                    MessageBox.Show(dlg, string.Format("已清理 {0} 个封面缓存文件。", n), "封面缓存已清理");
                };
                cacheBtns.Controls.AddRange(new Control[] { btnClrUnmatched, btnClrAllIdx, btnClrCovers });
                cachePanel.Controls.Add(lblCacheInfo, 0, 0);
                cachePanel.Controls.Add(cacheBtns, 0, 1);

                var lblDiagTitle = new Label
                {
                    Text = "最近一次引擎探测诊断日志（last_probe.log）：",
                    AutoSize = true,
                    Font = fontBold,
                    Tag = "primary",
                    Margin = UiScale.P(0, 2, 0, 4)
                };

                string diagContent = !string.IsNullOrWhiteSpace(lastProbeDiag)
                    ? lastProbeDiag
                    : (File.Exists(Program.ProbeLogPath) ? File.ReadAllText(Program.ProbeLogPath, Encoding.UTF8) : "尚未执行探测，点击「保存并立即重新核验」后将显示各引擎详细状态。");
                var txtDiag = new TextBox
                {
                    Dock = DockStyle.Fill,
                    Multiline = true,
                    ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical,
                    Font = fontMono,
                    Text = diagContent.Replace("\r\n", "\n").Replace("\n", "\r\n"),
                    Margin = UiScale.P(0, 0, 0, 10)
                };

                var btnRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false };
                var btnSaveScan = AppTheme.MakeDialogButton("保存并立即重新核验", "primary");
                btnSaveScan.Click += (s, e) =>
                {
                    config.searchApiProvider = cbo.SelectedIndex == 1 ? "serper" : cbo.SelectedIndex == 2 ? "brave" : "auto";
                    config.searchApiKey = (txtKey.Text ?? "").Trim();
                    Storage.SaveConfig(config);
                    triggerRescan = true;
                    dlg.Close();
                };
                var btnClose = AppTheme.MakeDialogButton("关闭", "neutral");
                btnClose.Click += (s, e) => dlg.Close();
                btnRow.Controls.Add(btnSaveScan);
                btnRow.Controls.Add(btnClose);

                tbl.Controls.Add(lblProv, 0, 0);
                tbl.Controls.Add(cbo, 1, 0);
                tbl.Controls.Add(lblKey, 0, 1);
                tbl.Controls.Add(txtKey, 1, 1);
                tbl.Controls.Add(lblHelp, 0, 2);
                tbl.SetColumnSpan(lblHelp, 2);
                tbl.Controls.Add(cachePanel, 0, 3);
                tbl.SetColumnSpan(cachePanel, 2);
                tbl.Controls.Add(lblDiagTitle, 0, 4);
                tbl.SetColumnSpan(lblDiagTitle, 2);
                tbl.Controls.Add(txtDiag, 0, 5);
                tbl.SetColumnSpan(txtDiag, 2);
                tbl.Controls.Add(btnRow, 0, 6);
                tbl.SetColumnSpan(btnRow, 2);

                dlg.Controls.Add(tbl);
                AppTheme.ApplyToForm(dlg);
                dlg.ShowDialog(owner);
            }
            return triggerRescan;
        }

        public static void ShowUpdateDialog(Form owner, PushConfig config)
        {
            ReleaseInfo pendingRelease = null;
            using (var fontBase = new Font("Microsoft YaHei UI", 9.5f))
            using (var fontBold = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold))
            using (var dlg = new Form())
            {
                dlg.AutoScaleMode = AutoScaleMode.None;
                dlg.Text = "检查更新与 GitHub 自动升级设置";
                dlg.Size = UiScale.Sz(620, 405);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.Font = fontBase;
                dlg.Padding = UiScale.P(18, 16, 18, 14);
                try { dlg.Icon = owner.Icon; } catch { }

                var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 7 };
                tbl.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
                for (int r = 0; r < 6; r++) tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

                var lblVer = new Label
                {
                    AutoSize = true,
                    Font = fontBold,
                    Tag = "primary",
                    Text = "当前版本：J助手 Windows v" + AppMeta.Version,
                    Margin = UiScale.P(0, 0, 0, 10)
                };

                var lblRepo = new Label { Text = "GitHub 仓库：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 8, 10, 8) };
                var txtRepo = new TextBox { Dock = DockStyle.Fill, Text = config.githubRepo ?? AppMeta.DefaultGitHubRepo, Margin = UiScale.P(0, 4, 0, 8) };

                var lblToken = new Label { Text = "更新密钥/口令：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 8, 10, 8) };
                var txtToken = new TextBox { Dock = DockStyle.Fill, Text = config.githubToken ?? "", Margin = UiScale.P(0, 4, 0, 8) };

                var inviteBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = UiScale.P(0, 0, 0, 6) };
                var btnPasteInvite = AppTheme.MakeDialogButton("从剪贴板粘贴口令", "card");
                var btnCopyInvite = AppTheme.MakeDialogButton("复制口令给朋友", "card");
                inviteBar.Controls.Add(btnPasteInvite);
                inviteBar.Controls.Add(btnCopyInvite);

                var chkAuto = new CheckBox
                {
                    Text = "启动时自动静默检查新版本（每 12 小时一次）",
                    AutoSize = true,
                    Checked = config.autoCheckUpdate,
                    Margin = UiScale.P(0, 4, 0, 8)
                };

                var lblStatus = new Label
                {
                    AutoSize = true,
                    Tag = "accent",
                    Text = "提示：私有仓库需填写只读 Token，或粘贴好友分享口令（JABLE-UPDATE::仓库::密钥）。与安卓版口令完全互通！",
                    MaximumSize = new Size(UiScale.S(565), 0),
                    Margin = UiScale.P(0, 2, 0, 10)
                };

                // Detect clipboard invite automatically on open
                var clipInv = AppUpdater.DetectInviteInClipboard(txtRepo.Text);
                if (clipInv != null && !string.IsNullOrEmpty(clipInv.Token) && string.IsNullOrWhiteSpace(config.githubToken))
                {
                    if (!string.IsNullOrEmpty(clipInv.Repo)) txtRepo.Text = clipInv.Repo;
                    txtToken.Text = clipInv.Token;
                    lblStatus.Text = "✓ 已自动识别剪贴板中的好友更新口令（仓库：" + clipInv.Repo + "），点击「保存并立即检查」即可升级！";
                }

                btnPasteInvite.Click += (s, e) =>
                {
                    var inv = AppUpdater.DetectInviteInClipboard(txtRepo.Text);
                    if (inv != null && !string.IsNullOrEmpty(inv.Token))
                    {
                        if (!string.IsNullOrEmpty(inv.Repo)) txtRepo.Text = inv.Repo;
                        txtToken.Text = inv.Token;
                        lblStatus.Text = "✓ 已自动解析并填入剪贴板更新口令（仓库：" + inv.Repo + "）。";
                    }
                    else
                    {
                        lblStatus.Text = "剪贴板中未检测到有效口令（JABLE-UPDATE::...）或 GitHub Token。";
                    }
                };

                Action saveInputs = () =>
                {
                    string rawRepo = (txtRepo.Text ?? "").Trim();
                    string rawToken = (txtToken.Text ?? "").Trim();
                    var parsed = AppUpdater.ParseInviteText(rawToken, rawRepo);
                    if (parsed != null)
                    {
                        if (!string.IsNullOrEmpty(parsed.Repo)) rawRepo = parsed.Repo;
                        rawToken = parsed.Token;
                        txtRepo.Text = rawRepo;
                        txtToken.Text = rawToken;
                    }
                    config.githubRepo = AppUpdater.NormalizeRepo(rawRepo);
                    config.githubToken = rawToken;
                    config.autoCheckUpdate = chkAuto.Checked;
                    Storage.SaveConfig(config);
                };

                btnCopyInvite.Click += (s, e) =>
                {
                    saveInputs();
                    string share = AppUpdater.BuildShareInviteText(config.githubRepo, config.githubToken);
                    if (string.IsNullOrEmpty(share))
                    {
                        MessageBox.Show(dlg, "请先填写有效的 GitHub 仓库与只读 Token。", "提示");
                        return;
                    }
                    Clipboard.SetText(share);
                    lblStatus.Text = "✓ 已复制好友分享口令到剪贴板，发送给朋友后在 Windows / 安卓版均可一键导入！";
                };

                var btnRow = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false };
                var btnCheck = AppTheme.MakeDialogButton("保存并立即检查更新", "primary");
                var btnSave = AppTheme.MakeDialogButton("仅保存设置", "card");
                var btnClose = AppTheme.MakeDialogButton("关闭", "neutral");
                btnClose.Click += (s, e) => dlg.Close();

                btnSave.Click += (s, e) =>
                {
                    saveInputs();
                    lblStatus.Text = "✓ 更新设置已保存。";
                };

                btnCheck.Click += async (s, e) =>
                {
                    saveInputs();
                    if (string.IsNullOrEmpty(config.githubRepo))
                    {
                        MessageBox.Show(dlg, "请先填写有效的 GitHub 仓库（格式：用户名/仓库名）。", "提示");
                        return;
                    }
                    btnCheck.Enabled = false;
                    btnSave.Enabled = false;
                    lblStatus.Text = "正在连接 GitHub 查询最新版本...";
                    try
                    {
                        string repo = config.githubRepo;
                        string token = config.githubToken;
                        var info = await Task.Run(() => AppUpdater.FetchLatestRelease(repo, token, CancellationToken.None));
                        config.lastUpdateCheckMs = AppUpdater.NowUnixMs();
                        Storage.SaveConfig(config);

                        if (AppUpdater.CompareVersions(info.CleanVersion, AppMeta.Version) > 0)
                        {
                            pendingRelease = info;
                            dlg.Close();
                        }
                        else
                        {
                            lblStatus.Text = string.Format("✓ 当前已是最新版本（本地 v{0}，GitHub 最新 {1}）。", AppMeta.Version, info.TagName);
                        }
                    }
                    catch (Exception ex)
                    {
                        lblStatus.Text = "✗ 检查失败：" + ex.Message;
                    }
                    finally
                    {
                        if (!dlg.IsDisposed)
                        {
                            btnCheck.Enabled = true;
                            btnSave.Enabled = true;
                        }
                    }
                };

                btnRow.Controls.Add(btnCheck);
                btnRow.Controls.Add(btnSave);
                btnRow.Controls.Add(btnClose);

                tbl.Controls.Add(lblVer, 0, 0);
                tbl.SetColumnSpan(lblVer, 2);
                tbl.Controls.Add(lblRepo, 0, 1);
                tbl.Controls.Add(txtRepo, 1, 1);
                tbl.Controls.Add(lblToken, 0, 2);
                tbl.Controls.Add(txtToken, 1, 2);
                tbl.Controls.Add(inviteBar, 1, 3);
                tbl.Controls.Add(chkAuto, 0, 4);
                tbl.SetColumnSpan(chkAuto, 2);
                tbl.Controls.Add(lblStatus, 0, 5);
                tbl.SetColumnSpan(lblStatus, 2);
                tbl.Controls.Add(btnRow, 0, 6);
                tbl.SetColumnSpan(btnRow, 2);

                dlg.Controls.Add(tbl);
                AppTheme.ApplyToForm(dlg);
                dlg.ShowDialog(owner);
            }

            if (pendingRelease != null)
            {
                AppUpdater.ShowUpdateAvailableDialog(owner, config, pendingRelease);
            }
        }

        public static void ShowBrowserSettingsDialog(Form owner, PushConfig config)
        {
            using (var fontBase = new Font("Microsoft YaHei UI", 9.5f))
            using (var dlg = new Form())
            {
                dlg.AutoScaleMode = AutoScaleMode.None;
                dlg.Text = "自定义播放浏览器设置";
                dlg.Size = UiScale.Sz(600, 315);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.Font = fontBase;
                dlg.Padding = UiScale.P(18, 16, 18, 14);
                try { dlg.Icon = owner.Icon; } catch { }

                var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 5 };
                tbl.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
                tbl.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                var lblPath = new Label { Text = "浏览器路径：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 8, 8, 8) };
                var txtPath = new TextBox { Dock = DockStyle.Fill, Text = config.browserPath ?? "", Margin = UiScale.P(0, 4, 8, 8) };
                var btnBrowse = AppTheme.MakeDialogButton("浏览...", "card");
                btnBrowse.Click += (s, e) =>
                {
                    using (var ofd = new OpenFileDialog())
                    {
                        ofd.Filter = "浏览器程序 (*.exe)|*.exe|所有文件 (*.*)|*.*";
                        ofd.Title = "选择用于播放影片的浏览器程序";
                        if (ofd.ShowDialog(dlg) == DialogResult.OK)
                            txtPath.Text = ofd.FileName;
                    }
                };

                var quickBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = UiScale.P(0, 0, 0, 8) };
                var btnSys = AppTheme.MakeDialogButton("恢复系统默认浏览器", "card");
                btnSys.Click += (s, e) => txtPath.Text = "";
                var btnEdge = AppTheme.MakeDialogButton("自动定位 Edge", "card");
                btnEdge.Click += (s, e) => FillKnownBrowser(dlg, txtPath, new[] {
                    @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                    @"C:\Program Files\Microsoft\Edge\Application\msedge.exe"
                }, "Microsoft Edge");
                var btnChrome = AppTheme.MakeDialogButton("自动定位 Chrome", "card");
                btnChrome.Click += (s, e) => FillKnownBrowser(dlg, txtPath, new[] {
                    @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                    @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Google\Chrome\Application\chrome.exe")
                }, "Google Chrome");
                var btnFirefox = AppTheme.MakeDialogButton("自动定位 Firefox", "card");
                btnFirefox.Click += (s, e) => FillKnownBrowser(dlg, txtPath, new[] {
                    @"C:\Program Files\Mozilla Firefox\firefox.exe",
                    @"C:\Program Files (x86)\Mozilla Firefox\firefox.exe"
                }, "Mozilla Firefox");
                quickBar.Controls.AddRange(new Control[] { btnSys, btnEdge, btnChrome, btnFirefox });

                var chkIncog = new CheckBox
                {
                    Text = "使用无痕 / 隐私模式打开 Jable 链接（仅在指定自定义浏览器时生效）",
                    AutoSize = true,
                    Checked = config.browserIncognito,
                    Margin = UiScale.P(0, 2, 0, 8)
                };

                var lblTip = new Label
                {
                    Dock = DockStyle.Fill,
                    Tag = "muted",
                    Text = "留空则使用 Windows 系统默认浏览器打开链接。\n自动支持 Edge (--inprivate)、Chrome/Brave (--incognito)、Firefox (-private-window)。"
                };

                var btnRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false };
                var btnSave = AppTheme.MakeDialogButton("保存设置", "primary");
                btnSave.Click += (s, e) =>
                {
                    string p = (txtPath.Text ?? "").Trim();
                    if (!string.IsNullOrEmpty(p) && !File.Exists(p))
                    {
                        MessageBox.Show(dlg, "指定的浏览器文件不存在，请重新选择或留空使用默认浏览器。", "路径无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    config.browserPath = p;
                    config.browserIncognito = chkIncog.Checked;
                    Storage.SaveConfig(config);
                    dlg.Close();
                };
                var btnCancel = AppTheme.MakeDialogButton("取消", "neutral");
                btnCancel.Click += (s, e) => dlg.Close();
                btnRow.Controls.Add(btnSave);
                btnRow.Controls.Add(btnCancel);

                tbl.Controls.Add(lblPath, 0, 0);
                tbl.Controls.Add(txtPath, 1, 0);
                tbl.Controls.Add(btnBrowse, 2, 0);
                tbl.Controls.Add(quickBar, 0, 1);
                tbl.SetColumnSpan(quickBar, 3);
                tbl.Controls.Add(chkIncog, 0, 2);
                tbl.SetColumnSpan(chkIncog, 3);
                tbl.Controls.Add(lblTip, 0, 3);
                tbl.SetColumnSpan(lblTip, 3);
                tbl.Controls.Add(btnRow, 0, 4);
                tbl.SetColumnSpan(btnRow, 3);

                dlg.Controls.Add(tbl);
                AppTheme.ApplyToForm(dlg);
                dlg.ShowDialog(owner);
            }
        }

        static void FillKnownBrowser(Form owner, TextBox txtPath, string[] candidates, string name)
        {
            foreach (var p in candidates)
            {
                if (!string.IsNullOrEmpty(p) && File.Exists(p))
                {
                    txtPath.Text = p;
                    return;
                }
            }
            MessageBox.Show(owner, "未在常见安装路径中找到 " + name + "，请点击「浏览...」手动选择。", "未检测到");
        }

        public static bool ShowSeenHistoryDialog(Form owner, WatchlistData watchlist)
        {
            bool changed = false;
            if (watchlist == null) return false;
            if (watchlist.seenVideoCodes == null) watchlist.seenVideoCodes = new List<string>();

            using (var fontBase = new Font("Microsoft YaHei UI", 9.5f))
            using (var fontMono = new Font("Consolas", 10f))
            using (var dlg = new Form())
            {
                dlg.AutoScaleMode = AutoScaleMode.None;
                dlg.Text = "已看去重记录管理";
                dlg.Size = UiScale.Sz(480, 520);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.Font = fontBase;
                dlg.Padding = UiScale.P(14, 12, 14, 12);
                try { dlg.Icon = owner.Icon; } catch { }

                var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
                tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                var lblInfo = new Label { AutoSize = true, Tag = "primary", Margin = UiScale.P(0, 0, 0, 6) };
                var txtSearch = new TextBox { Dock = DockStyle.Fill, Margin = UiScale.P(0, 0, 0, 8) };
                var lst = new ListBox
                {
                    Dock = DockStyle.Fill,
                    SelectionMode = SelectionMode.MultiExtended,
                    Font = fontMono,
                    BorderStyle = BorderStyle.FixedSingle,
                    Margin = UiScale.P(0, 0, 0, 10)
                };

                Action bindList = () =>
                {
                    string kw = (txtSearch.Text ?? "").Trim();
                    lst.BeginUpdate();
                    lst.Items.Clear();
                    var items = watchlist.seenVideoCodes
                        .Where(c => kw.Length == 0 || c.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                        .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    foreach (var c in items) lst.Items.Add(c);
                    lst.EndUpdate();
                    lblInfo.Text = string.Format("共 {0} 个已看番号（当前筛选显示 {1} 个，支持 Ctrl/Shift 多选撤销）：", watchlist.seenVideoCodes.Count, items.Count);
                };
                txtSearch.TextChanged += (s, e) => bindList();
                bindList();

                var btnRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false };
                var btnClose = AppTheme.MakeDialogButton("关闭", "neutral");
                btnClose.Click += (s, e) => dlg.Close();

                var btnRemove = AppTheme.MakeDialogButton("撤销选中已看", "primary");
                btnRemove.Click += (s, e) =>
                {
                    if (lst.SelectedItems.Count == 0)
                    {
                        MessageBox.Show(dlg, "请先选中至少一个番号。", "提示");
                        return;
                    }
                    var toDel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var o in lst.SelectedItems) toDel.Add(Convert.ToString(o));
                    watchlist.seenVideoCodes.RemoveAll(c => toDel.Contains(c));
                    Storage.SaveWatchlist(watchlist);
                    changed = true;
                    bindList();
                };

                var btnClearAll = AppTheme.MakeDialogButton("清空全部", "danger");
                btnClearAll.Click += (s, e) =>
                {
                    if (watchlist.seenVideoCodes.Count == 0) return;
                    if (MessageBox.Show(dlg, string.Format("确定清空全部 {0} 条已看去重记录吗？清空后所有近期影片将恢复为「未看」。", watchlist.seenVideoCodes.Count),
                        "确认清空", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    {
                        watchlist.seenVideoCodes.Clear();
                        Storage.SaveWatchlist(watchlist);
                        changed = true;
                        bindList();
                    }
                };

                btnRow.Controls.Add(btnClose);
                btnRow.Controls.Add(btnRemove);
                btnRow.Controls.Add(btnClearAll);

                tbl.Controls.Add(lblInfo, 0, 0);
                tbl.Controls.Add(txtSearch, 0, 1);
                tbl.Controls.Add(lst, 0, 2);
                tbl.Controls.Add(btnRow, 0, 3);
                dlg.Controls.Add(tbl);

                AppTheme.ApplyToForm(dlg);
                dlg.ShowDialog(owner);
            }
            return changed;
        }

        public static void HandleExportWatchlist(Form owner, WatchlistData watchlist)
        {
            using (var sfd = new SaveFileDialog())
            {
                sfd.Title = "导出名单（兼容安卓版 watchlist.json）";
                sfd.Filter = "JSON 名单文件 (*.json)|*.json|所有文件 (*.*)|*.*";
                sfd.FileName = "watchlist_" + DateTime.Now.ToString("yyyyMMdd") + ".json";
                if (sfd.ShowDialog(owner) == DialogResult.OK)
                {
                    try
                    {
                        Storage.ExportWatchlist(watchlist, sfd.FileName);
                        MessageBox.Show(owner,
                            string.Format("导出成功！\n包含 {0} 位女优、{1} 条已看记录、{2} 条收藏记录。\n文件：{3}",
                                watchlist.top20.Count, watchlist.seenVideoCodes.Count, watchlist.favoriteCodes.Count, sfd.FileName),
                            "导出完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(owner, "导出失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        public static bool HandleImportWatchlist(Form owner, WatchlistData current, out WatchlistData updated)
        {
            updated = current;
            using (var ofd = new OpenFileDialog())
            {
                ofd.Title = "导入名单（支持 Windows / 安卓版 watchlist.json）";
                ofd.Filter = "JSON 名单文件 (*.json)|*.json|所有文件 (*.*)|*.*";
                if (ofd.ShowDialog(owner) != DialogResult.OK) return false;

                var modeChoice = MessageBox.Show(owner,
                    "请选择导入方式：\n\n" +
                    "• 点击「是」：合并模式（保留现有女优/已看/收藏，仅补充新内容，推荐）\n" +
                    "• 点击「否」：覆盖模式（用导入文件完全替换当前名单与记录）\n" +
                    "• 点击「取消」：取消导入",
                    "选择导入模式",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Question);
                if (modeChoice == DialogResult.Cancel) return false;

                bool overwrite = (modeChoice == DialogResult.No);
                try
                {
                    int addedAct, addedSeen, addedFav;
                    updated = Storage.ImportWatchlist(ofd.FileName, current, overwrite, out addedAct, out addedSeen, out addedFav);
                    string summary = overwrite
                        ? string.Format("覆盖导入成功！当前共 {0} 位女优、{1} 条已看记录、{2} 条收藏记录。", addedAct, addedSeen, addedFav)
                        : string.Format("合并导入成功！新增 {0} 位女优、{1} 条已看记录、{2} 条收藏记录。", addedAct, addedSeen, addedFav);
                    MessageBox.Show(owner, summary, "导入完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return true;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(owner, "导入失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }
            }
        }
    }
}
