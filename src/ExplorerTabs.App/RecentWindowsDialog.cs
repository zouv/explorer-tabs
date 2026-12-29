using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ExplorerTabs.Core;

namespace ExplorerTabs.App
{
    /// <summary>Recently opened window directories, newest first. The dialog only collects a
    /// checked selection; the host appends the selected directories as new tabs.</summary>
    internal sealed class RecentWindowsDialog : ShellDialog
    {
        private readonly ListView list = new ListView();
        private readonly Label status = new Label();
        private readonly ActionButton selectAll = new ActionButton("全选") { Width = 72, Height = 28 };
        private readonly ActionButton selectNone = new ActionButton("全不选") { Width = 82, Height = 28 };
        private readonly ActionButton restore = new ActionButton("恢复选中窗口", true) { Width = 122, Height = 30 };
        private readonly ActionButton cancel = new ActionButton("取消") { DialogResult = DialogResult.Cancel, Width = 90, Height = 30 };
        private readonly int availableSlots;
        private bool updating;

        public IReadOnlyList<RecentWindowEntry> SelectedEntries { get; private set; } = Array.Empty<RecentWindowEntry>();

        public RecentWindowsDialog(IReadOnlyList<RecentWindowEntry> entries, int availableSlots)
        {
            this.availableSlots = Math.Max(0, availableSlots);
            Text = "最近打开的窗口";
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false;
            ClientSize = new Size(780, 470);
            BackColor = Color.White;

            var outer = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, Padding = new Padding(14, 12, 14, 10), ColumnCount = 1, RowCount = 4,
                BackColor = Color.White
            };
            outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            outer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            outer.Controls.Add(new Label
            {
                Dock = DockStyle.Fill, AutoEllipsis = true, UseMnemonic = false,
                ForeColor = Color.FromArgb(91, 104, 123),
                Text = "按最近打开时间倒序列出成功打开过的窗口目录；勾选后恢复会追加为新标签，不关闭现有标签，也不影响原窗口状态。"
            }, 0, 0);

            ConfigureList();
            foreach (var entry in entries.OrderByDescending(e => e.OpenedUtcTicks).ThenBy(e => e.Directory, StringComparer.OrdinalIgnoreCase))
            {
                string display = FolderTarget.Display(entry.Directory);
                var item = new ListViewItem(string.IsNullOrEmpty(entry.Alias) ? "（无别名）" : entry.Alias)
                {
                    Tag = entry.Copy(), ToolTipText = display
                };
                item.SubItems.Add(display);
                item.SubItems.Add(entry.OpenedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
                list.Items.Add(item);
            }
            if (list.Items.Count == 0)
                status.Text = "暂无最近打开的窗口记录。";
            list.ItemChecked += (_, __) => { if (!updating) UpdateStatus(); };
            outer.Controls.Add(list, 0, 1);

            selectAll.Click += (_, __) => SelectAll();
            selectNone.Click += (_, __) => SelectNone();
            status.Dock = DockStyle.Fill; status.AutoEllipsis = true; status.TextAlign = ContentAlignment.MiddleLeft;
            status.ForeColor = Color.FromArgb(108, 122, 143);
            var summaryRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Color.White };
            summaryRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            summaryRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            summaryRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            selectAll.Margin = new Padding(0, 2, 6, 2);
            selectNone.Margin = new Padding(0, 2, 10, 2);
            summaryRow.Controls.Add(selectAll, 0, 0);
            summaryRow.Controls.Add(selectNone, 1, 0);
            summaryRow.Controls.Add(status, 2, 0);
            outer.Controls.Add(summaryRow, 0, 2);

            restore.Click += (_, __) => Accept();
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Color.White };
            buttons.Controls.AddRange(new Control[] { cancel, restore });
            outer.Controls.Add(buttons, 0, 3);
            Controls.Add(outer);

            AcceptButton = restore; CancelButton = cancel;
            selectAll.Enabled = list.Items.Count > 0 && availableSlots > 0;
            selectNone.Enabled = list.Items.Count > 0;
            UpdateStatus();
            DialogStyle.Apply(this);
        }

        private void ConfigureList()
        {
            list.Dock = DockStyle.Fill;
            list.View = View.Details;
            list.CheckBoxes = true;
            list.FullRowSelect = true;
            list.MultiSelect = true;
            list.HideSelection = false;
            list.BorderStyle = BorderStyle.FixedSingle;
            list.ShowItemToolTips = true;
            list.AccessibleName = "最近打开的窗口";
            list.Columns.Add("标签别名", 130);
            list.Columns.Add("窗口目录", 450);
            list.Columns.Add("最近打开", 136);
        }

        private void SelectAll()
        {
            updating = true;
            try
            {
                int limit = Math.Min(list.Items.Count, availableSlots);
                for (int i = 0; i < list.Items.Count; i++) list.Items[i].Checked = i < limit;
            }
            finally { updating = false; }
            UpdateStatus();
        }

        private void SelectNone()
        {
            updating = true;
            try
            {
                foreach (ListViewItem item in list.Items) item.Checked = false;
            }
            finally { updating = false; }
            UpdateStatus();
        }

        private void UpdateStatus()
        {
            int selected = list.Items.Cast<ListViewItem>().Count(i => i.Checked);
            if (list.Items.Count == 0)
            {
                status.Text = "暂无最近打开的窗口记录。";
                status.ForeColor = Color.FromArgb(108, 122, 143);
            }
            else if (selected > availableSlots)
            {
                status.Text = $"已选择 {selected} 个，但标签总数最多 100，当前还可追加 {availableSlots} 个，请减少勾选。";
                status.ForeColor = Color.Firebrick;
            }
            else if (selected > 0)
            {
                status.Text = $"已选择 {selected} 个窗口目录；恢复后会追加为新标签。";
                status.ForeColor = Color.FromArgb(31, 86, 183);
            }
            else
            {
                status.Text = "勾选要恢复的窗口目录；恢复后会追加为新标签，不关闭现有标签。";
                status.ForeColor = Color.FromArgb(108, 122, 143);
            }
            restore.Enabled = selected > 0 && selected <= availableSlots;
        }

        private void Accept()
        {
            var selected = list.Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => ((RecentWindowEntry)i.Tag).Copy()).ToArray();
            if (selected.Length == 0 || selected.Length > availableSlots) return;
            SelectedEntries = selected;
            DialogResult = DialogResult.OK;
        }
    }
}
