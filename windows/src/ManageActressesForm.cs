using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace JableTop20Tracker
{
    public class ManageActressesForm : Form
    {
        public List<ActressInfo> ResultList { get; private set; }
        public bool OpenedJsonExternally { get; private set; }

        List<ActressInfo> workingList;
        DataGridView dgv;
        TextBox txtName, txtJpName, txtUrl;
        Label lblCount, lblSuggestHeader;
        ListBox lstSuggest;
        System.Windows.Forms.Timer suggestDebounceTimer;
        bool suppressSuggest = false;
        int suggestSeq = 0;
        string pendingSuggestQuery = "";

        Font fontBase, fontBold, fontSmallBold, fontList;

        public ManageActressesForm(WatchlistData wl)
        {
            AutoScaleMode = AutoScaleMode.None;
            Text = "自定义追踪女优名单（支持增删、改名与排序）";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Size = UiScale.Sz(920, 660);
            MinimumSize = UiScale.Sz(820, 560);
            StartPosition = FormStartPosition.CenterParent;

            fontBase = new Font("Microsoft YaHei UI", 10f);
            fontBold = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            fontSmallBold = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            fontList = new Font("Microsoft YaHei UI", 9.5f);
            Font = fontBase;

            workingList = (wl != null && wl.top20 != null ? wl.top20 : new List<ActressInfo>())
                .Select((a, idx) => new ActressInfo
                {
                    rank = idx + 1,
                    name = a.name ?? "",
                    jpName = string.IsNullOrWhiteSpace(a.jpName) ? (a.name ?? "") : a.jpName,
                    modelUrl = a.modelUrl ?? "-"
                }).ToList();

            BuildUI();
            AppTheme.ApplyToForm(this);
            BindGrid(0);
        }

        void BuildUI()
        {
            var topBar = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                Tag = "surface",
                Padding = UiScale.P(14, 10, 14, 10)
            };
            topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            lblCount = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = fontBold,
                Tag = "primary"
            };

            var topBtns = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            var btnReset = AppTheme.MakeDialogButton("恢复默认 Top 20", "amber");
            btnReset.Click += (s, e) =>
            {
                if (MessageBox.Show(this, "确定恢复为默认 Top 20 名单吗？（不会影响已看与收藏记录）", "确认恢复", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    workingList = Storage.CreateDefaultWatchlist().top20;
                    BindGrid(0);
                }
            };

            var btnOpenJson = AppTheme.MakeDialogButton("高级：打开 JSON", "neutral");
            btnOpenJson.Click += (s, e) =>
            {
                try
                {
                    OpenedJsonExternally = true;
                    Process.Start(new ProcessStartInfo(Program.WatchlistPath) { UseShellExecute = true });
                }
                catch (Exception ex) { MessageBox.Show(this, "无法打开文件：" + ex.Message); }
            };

            topBtns.Controls.Add(btnReset);
            topBtns.Controls.Add(btnOpenJson);
            topBar.Controls.Add(lblCount, 0, 0);
            topBar.Controls.Add(topBtns, 1, 0);

            dgv = new DataGridView
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                ReadOnly = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight = UiScale.S(40),
                AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
                {
                    Padding = UiScale.P(8, 6, 8, 6)
                }
            };
            dgv.RowTemplate.Height = UiScale.S(40);
            dgv.DefaultCellStyle = new DataGridViewCellStyle
            {
                Font = fontBase,
                Padding = UiScale.P(8, 6, 8, 6),
                Alignment = DataGridViewContentAlignment.MiddleLeft
            };
            dgv.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                Font = fontBold,
                Padding = UiScale.P(8, 6, 8, 6)
            };
            dgv.EnableHeadersVisualStyles = false;
            dgv.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rank", HeaderText = "排序", FillWeight = 10 });
            dgv.Columns.Add(new DataGridViewTextBoxColumn { Name = "DisplayName", HeaderText = "显示名（中文/备注）", FillWeight = 26 });
            dgv.Columns.Add(new DataGridViewTextBoxColumn { Name = "JpName", HeaderText = "日文检索名（用于查新片）", FillWeight = 26 });
            dgv.Columns.Add(new DataGridViewTextBoxColumn { Name = "Url", HeaderText = "Jable 主页链接（选填）", FillWeight = 38 });
            dgv.SelectionChanged += (s, e) => LoadSelectedToInputs();

            var editPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                ColumnCount = 4,
                RowCount = 6,
                Tag = "subpanel",
                Padding = UiScale.P(14, 12, 14, 12)
            };
            editPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            editPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            editPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            editPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

            var lbl1 = new Label { Text = "显示名：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 6, 6, 8) };
            txtName = new TextBox { Dock = DockStyle.Fill, Margin = UiScale.P(0, 2, 16, 8) };

            var lbl2 = new Label { Text = "日文检索名：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 6, 6, 8) };
            txtJpName = new TextBox { Dock = DockStyle.Fill, Margin = UiScale.P(0, 2, 0, 8) };

            lblSuggestHeader = new Label
            {
                AutoSize = true,
                Visible = false,
                Tag = "accent",
                Font = fontSmallBold,
                Margin = UiScale.P(0, 0, 0, 4),
                Text = "联想建议（点击自动补充中文全名与日文全名）："
            };
            lstSuggest = new ListBox
            {
                Dock = DockStyle.Fill,
                Visible = false,
                Height = UiScale.S(110),
                BorderStyle = BorderStyle.FixedSingle,
                Font = fontList,
                Margin = UiScale.P(0, 0, 0, 8)
            };
            lstSuggest.Click += (s, e) => ApplySelectedSuggestion();
            lstSuggest.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { ApplySelectedSuggestion(); e.Handled = true; } };

            suggestDebounceTimer = new System.Windows.Forms.Timer { Interval = 350 };
            suggestDebounceTimer.Tick += (s, e) =>
            {
                suggestDebounceTimer.Stop();
                TriggerOnlineSuggest(pendingSuggestQuery, suggestSeq);
            };

            txtName.TextChanged += (s, e) => OnSuggestInputChanged(txtName.Text);
            txtJpName.TextChanged += (s, e) => OnSuggestInputChanged(txtJpName.Text);

            var lbl3 = new Label { Text = "主页链接：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = UiScale.P(0, 6, 6, 8) };
            txtUrl = new TextBox { Dock = DockStyle.Fill, Margin = UiScale.P(0, 2, 0, 8) };

            var lblTip = new Label
            {
                AutoSize = true,
                Tag = "muted",
                Margin = UiScale.P(0, 2, 0, 10),
                Text = "提示：输入中文、日文、曾用名或拼音首字母（如「凪」「桥本」「msyy」）即可联想并自动补全中/日文全名"
            };

            var actionBar = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var leftActions = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = Padding.Empty };
            var btnAdd = AppTheme.MakeDialogButton("新增女优", "green");
            btnAdd.Click += (s, e) => AddActress();

            var btnUpdate = AppTheme.MakeDialogButton("修改选中", "primary");
            btnUpdate.Click += (s, e) => UpdateSelected();

            var btnUp = AppTheme.MakeDialogButton("上移", "card");
            btnUp.Click += (s, e) => MoveSelected(-1);

            var btnDown = AppTheme.MakeDialogButton("下移", "card");
            btnDown.Click += (s, e) => MoveSelected(1);

            var btnDel = AppTheme.MakeDialogButton("删除选中", "danger");
            btnDel.Click += (s, e) => DeleteSelected();

            leftActions.Controls.AddRange(new Control[] { btnAdd, btnUpdate, btnUp, btnDown, btnDel });

            var rightActions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            var btnSaveClose = AppTheme.MakeDialogButton("保存名单并关闭", "primary");
            btnSaveClose.Click += (s, e) =>
            {
                if (workingList.Count == 0)
                {
                    MessageBox.Show(this, "名单不能为空，请至少保留一位女优。", "提示");
                    return;
                }
                ResultList = workingList;
                DialogResult = DialogResult.OK;
                Close();
            };

            var btnCancel = AppTheme.MakeDialogButton("取消", "card");
            btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

            rightActions.Controls.Add(btnSaveClose);
            rightActions.Controls.Add(btnCancel);

            actionBar.Controls.Add(leftActions, 0, 0);
            actionBar.Controls.Add(rightActions, 1, 0);

            editPanel.Controls.Add(lbl1, 0, 0);
            editPanel.Controls.Add(txtName, 1, 0);
            editPanel.Controls.Add(lbl2, 2, 0);
            editPanel.Controls.Add(txtJpName, 3, 0);
            editPanel.Controls.Add(lblSuggestHeader, 0, 1);
            editPanel.SetColumnSpan(lblSuggestHeader, 4);
            editPanel.Controls.Add(lstSuggest, 0, 2);
            editPanel.SetColumnSpan(lstSuggest, 4);
            editPanel.Controls.Add(lbl3, 0, 3);
            editPanel.Controls.Add(txtUrl, 1, 3);
            editPanel.SetColumnSpan(txtUrl, 3);
            editPanel.Controls.Add(lblTip, 0, 4);
            editPanel.SetColumnSpan(lblTip, 4);
            editPanel.Controls.Add(actionBar, 0, 5);
            editPanel.SetColumnSpan(actionBar, 4);

            Controls.Add(dgv);
            Controls.Add(topBar);
            Controls.Add(editPanel);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (suggestDebounceTimer != null)
            {
                suggestDebounceTimer.Stop();
                suggestDebounceTimer.Dispose();
                suggestDebounceTimer = null;
            }
            DisposeFont(ref fontBase);
            DisposeFont(ref fontBold);
            DisposeFont(ref fontSmallBold);
            DisposeFont(ref fontList);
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

        int SelectedIndex()
        {
            if (dgv.SelectedRows.Count == 0) return -1;
            return dgv.SelectedRows[0].Index;
        }

        void BindGrid(int selectIdx)
        {
            dgv.Rows.Clear();
            for (int i = 0; i < workingList.Count; i++)
            {
                workingList[i].rank = i + 1;
                var a = workingList[i];
                int rIdx = dgv.Rows.Add("#" + a.rank, a.name, a.jpName, a.modelUrl);
                dgv.Rows[rIdx].Height = UiScale.S(40);
            }
            lblCount.Text = string.Format("当前自定义名单：共 {0} 位女优（数量不限，可自由增删排序）", workingList.Count);
            if (workingList.Count > 0)
            {
                int idx = Math.Max(0, Math.Min(selectIdx, workingList.Count - 1));
                dgv.Rows[idx].Selected = true;
                dgv.FirstDisplayedScrollingRowIndex = Math.Max(0, idx - 3);
                LoadSelectedToInputs();
            }
            else
            {
                txtName.Text = "";
                txtJpName.Text = "";
                txtUrl.Text = "";
            }
        }

        void LoadSelectedToInputs()
        {
            int idx = SelectedIndex();
            if (idx < 0 || idx >= workingList.Count) return;
            var a = workingList[idx];
            suppressSuggest = true;
            try
            {
                txtName.Text = a.name ?? "";
                txtJpName.Text = a.jpName ?? "";
                txtUrl.Text = (a.modelUrl == "-" ? "" : a.modelUrl) ?? "";
                HideSuggestions();
            }
            finally { suppressSuggest = false; }
        }

        void HideSuggestions()
        {
            suggestSeq++;
            if (suggestDebounceTimer != null) suggestDebounceTimer.Stop();
            if (lblSuggestHeader != null) lblSuggestHeader.Visible = false;
            if (lstSuggest != null) { lstSuggest.Visible = false; lstSuggest.Items.Clear(); }
        }

        void OnSuggestInputChanged(string rawText)
        {
            if (suppressSuggest) return;
            string q = (rawText ?? "").Trim();
            suggestSeq++;
            int mySeq = suggestSeq;
            suggestDebounceTimer.Stop();

            if (string.IsNullOrEmpty(q))
            {
                HideSuggestions();
                return;
            }

            var local = ActressSuggester.SearchLocal(q, 6);
            lstSuggest.Items.Clear();
            foreach (var item in local) lstSuggest.Items.Add(item);

            if (local.Count > 0)
            {
                lblSuggestHeader.Text = "联想建议（点击自动补充中文全名与日文全名）：";
                lblSuggestHeader.Visible = true;
                lstSuggest.Visible = true;
            }
            else
            {
                lblSuggestHeader.Text = "正在联网联想「" + q + "」...";
                lblSuggestHeader.Visible = true;
                lstSuggest.Visible = false;
            }

            if (local.Count < 5)
            {
                pendingSuggestQuery = q;
                suggestDebounceTimer.Start();
            }
        }

        void TriggerOnlineSuggest(string q, int mySeq)
        {
            if (string.IsNullOrWhiteSpace(q)) return;
            var existingJp = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var obj in lstSuggest.Items)
            {
                var sug = obj as ActressSuggestion;
                if (sug != null) existingJp.Add(sug.JpName);
            }

            Task.Run(() =>
            {
                var online = ActressSuggester.SearchOnline(q, existingJp, 5);
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (IsDisposed || suggestSeq != mySeq) return;
                        foreach (var item in online) lstSuggest.Items.Add(item);
                        if (lstSuggest.Items.Count > 0)
                        {
                            lblSuggestHeader.Text = "联想建议（点击自动补充中文全名与日文全名）：";
                            lblSuggestHeader.Visible = true;
                            lstSuggest.Visible = true;
                        }
                        else
                        {
                            lblSuggestHeader.Visible = false;
                            lstSuggest.Visible = false;
                        }
                    }));
                }
                catch { }
            });
        }

        void ApplySelectedSuggestion()
        {
            var sug = lstSuggest.SelectedItem as ActressSuggestion;
            if (sug == null) return;
            suppressSuggest = true;
            try
            {
                txtName.Text = sug.CnName;
                txtJpName.Text = sug.JpName;
                HideSuggestions();
            }
            finally { suppressSuggest = false; }
        }

        void AddActress()
        {
            string name = (txtName.Text ?? "").Trim();
            string jp = (txtJpName.Text ?? "").Trim();
            string url = (txtUrl.Text ?? "").Trim();
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(jp))
            {
                MessageBox.Show(this, "请至少填写「显示名」或「日文检索名」。", "提示");
                return;
            }
            if (string.IsNullOrEmpty(name)) name = jp;
            if (string.IsNullOrEmpty(jp)) jp = name;
            if (string.IsNullOrEmpty(url)) url = "-";

            if (workingList.Any(x => string.Equals(x.jpName, jp, StringComparison.OrdinalIgnoreCase) || string.Equals(x.name, name, StringComparison.OrdinalIgnoreCase)))
            {
                if (MessageBox.Show(this, "名单中似乎已有同名女优「" + name + "」，仍要继续添加吗？", "重复提示", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
            }

            workingList.Add(new ActressInfo { rank = workingList.Count + 1, name = name, jpName = jp, modelUrl = url });
            BindGrid(workingList.Count - 1);
        }

        void UpdateSelected()
        {
            int idx = SelectedIndex();
            if (idx < 0 || idx >= workingList.Count)
            {
                MessageBox.Show(this, "请先在上方列表中选中一位女优。", "提示");
                return;
            }
            string name = (txtName.Text ?? "").Trim();
            string jp = (txtJpName.Text ?? "").Trim();
            string url = (txtUrl.Text ?? "").Trim();
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(jp))
            {
                MessageBox.Show(this, "显示名与日文检索名不能同时为空。", "提示");
                return;
            }
            workingList[idx].name = string.IsNullOrEmpty(name) ? jp : name;
            workingList[idx].jpName = string.IsNullOrEmpty(jp) ? name : jp;
            workingList[idx].modelUrl = string.IsNullOrEmpty(url) ? "-" : url;
            BindGrid(idx);
        }

        void MoveSelected(int delta)
        {
            int idx = SelectedIndex();
            int target = idx + delta;
            if (idx < 0 || target < 0 || target >= workingList.Count) return;
            var tmp = workingList[idx];
            workingList[idx] = workingList[target];
            workingList[target] = tmp;
            BindGrid(target);
        }

        void DeleteSelected()
        {
            int idx = SelectedIndex();
            if (idx < 0 || idx >= workingList.Count) return;
            var a = workingList[idx];
            if (MessageBox.Show(this, "确定从追踪名单中移除「" + a.name + "」吗？", "确认删除", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                workingList.RemoveAt(idx);
                BindGrid(idx);
            }
        }
    }
}
