using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using ExplorerTabs.Core;

namespace ExplorerTabs.App
{
    /// <summary>One currently open ExplorerTabs tab offered as a directory shortcut.</summary>
    internal sealed class TabDirectoryChoice
    {
        public string Title { get; }
        public string Directory { get; }
        public TabDirectoryChoice(string title, string directory) { Title = title; Directory = directory; }
        public override string ToString() => Title + "  ·  " + FolderTarget.Display(Directory);
    }

    /// <summary>Directory prompt for library edits: type an absolute path, pick a folder, or reuse
    /// an open tab directory. Validation only normalizes the path and checks existence; the dialog
    /// never opens Explorer.</summary>
    internal sealed class DirectoryInputDialog : ShellDialog
    {
        private readonly TextBox path = new TextBox { Dock = DockStyle.Fill };
        private readonly Label error = new Label { Dock = DockStyle.Fill, AutoSize = true, ForeColor = Color.Firebrick };
        private readonly ComboBox tabChoices = new ComboBox
        {
            Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = "从当前标签选择窗口目录", MaxDropDownItems = 12, DropDownWidth = 520
        };
        public string Directory { get; private set; } = "";

        public DirectoryInputDialog(string title, string initialPath) : this(title, initialPath, Array.Empty<TabDirectoryChoice>()) { }

        public DirectoryInputDialog(string title, string initialPath, IReadOnlyList<TabDirectoryChoice> openTabs)
        {
            var choices = openTabs ?? Array.Empty<TabDirectoryChoice>();
            bool hasOpenTabs = choices.Count > 0;
            Text = title;
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false;
            ClientSize = new Size(560, hasOpenTabs ? 252 : 218);
            BackColor = Color.White;

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, Padding = new Padding(16, 14, 16, 12),
                ColumnCount = 1, RowCount = hasOpenTabs ? 6 : 5, BackColor = Color.White
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            if (hasOpenTabs) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));

            int row = 0;
            layout.Controls.Add(new Label
            {
                Text = "输入完整窗口目录路径，或点击“浏览…”选择文件夹；支持本地盘符与 UNC 路径。",
                Dock = DockStyle.Fill, ForeColor = Color.FromArgb(91, 104, 123)
            }, 0, row++);

            if (hasOpenTabs)
            {
                var pickRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Color.White };
                pickRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
                pickRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                pickRow.Controls.Add(new Label
                {
                    Text = "从当前标签选择：", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                    ForeColor = Color.FromArgb(91, 104, 123)
                }, 0, 0);
                foreach (var choice in choices) tabChoices.Items.Add(choice);
                tabChoices.SelectedIndexChanged += (_, __) =>
                {
                    if (tabChoices.SelectedItem is TabDirectoryChoice choice) { path.Text = choice.Directory; error.Text = ""; }
                };
                pickRow.Controls.Add(tabChoices, 1, 0);
                layout.Controls.Add(pickRow, 0, row++);
            }

            var inputRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Color.White };
            inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
            path.AccessibleName = "窗口目录路径";
            var browse = new ActionButton("浏览…") { Width = 84, Height = 30, Dock = DockStyle.Right, Margin = new Padding(8, 1, 0, 1) };
            browse.AccessibleName = "浏览窗口目录";
            browse.Click += (_, __) => Browse();
            inputRow.Controls.Add(path, 0, 0); inputRow.Controls.Add(browse, 1, 0);
            layout.Controls.Add(inputRow, 0, row++);
            layout.Controls.Add(error, 0, row++);
            row++; // flexible spacer row

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Color.White };
            var cancel = new ActionButton("取消") { DialogResult = DialogResult.Cancel, Width = 90, Height = 30 };
            var ok = new ActionButton("确定", true) { Width = 90, Height = 30 };
            ok.Click += (_, __) => Accept();
            buttons.Controls.Add(cancel); buttons.Controls.Add(ok);
            layout.Controls.Add(buttons, 0, row);

            Controls.Add(layout);
            path.Text = initialPath ?? "";
            AcceptButton = ok; CancelButton = cancel;
            Shown += (_, __) => { path.Focus(); path.SelectAll(); };
            DialogStyle.Apply(this);
        }

        private void Browse()
        {
            using (var picker = new FolderBrowserDialog { Description = Text, ShowNewFolderButton = false })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                path.Text = picker.SelectedPath; error.Text = "";
            }
        }

        private void Accept()
        {
            try
            {
                string normalized = FolderTarget.Normalize(path.Text);
                if (!FolderTarget.IsThisPc(normalized) && !System.IO.Directory.Exists(normalized))
                    throw new ArgumentException("窗口目录不存在或无法访问，请检查路径。");
                Directory = normalized;
                DialogResult = DialogResult.OK;
            }
            catch (Exception issue) when (issue is ArgumentException || issue is NotSupportedException || issue is PathTooLongException)
            { error.Text = issue.Message; path.Focus(); }
        }
    }
}
