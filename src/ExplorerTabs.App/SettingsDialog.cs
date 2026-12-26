using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ExplorerTabs.Core;

namespace ExplorerTabs.App
{
    internal sealed class SettingsDialog : ShellDialog
    {
        private const int CheckTextIndent = 28;
        private const string GlobalHotkeyHintText =
            "点击输入框后按下组合键（Ctrl / Alt / Shift + 字母、数字或 F1–F12）；Esc 清空停用。";
        private readonly ComboBox mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
        private readonly ThemedCheckBox shortcuts = new ThemedCheckBox("启用宿主快捷键");
        private readonly ThemedCheckBox wrap = new ThemedCheckBox("多行标签栏");
        private readonly NumericUpDown maximumRows = new NumericUpDown
        { Minimum = 2, Maximum = 8, Width = 80, BorderStyle = BorderStyle.None, TextAlign = HorizontalAlignment.Center };
        private readonly ThemedCheckBox remember = new ThemedCheckBox("自动保存窗口记录");
        private readonly TextBox directory = new TextBox { MaxLength = 4096, BorderStyle = BorderStyle.None };
        private readonly TextBox globalHotkey = new TextBox
        { ReadOnly = true, BorderStyle = BorderStyle.None, ShortcutsEnabled = false, Cursor = Cursors.Hand };
        private readonly Label error = new Label
        { Dock = DockStyle.Fill, ForeColor = Color.Firebrick, BackColor = Color.White, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        private readonly ThemedCheckBox hideToTrayOnGlobalHotkey = new ThemedCheckBox("隐藏到系统托盘");
        private readonly Label globalHotkeyHint = new Label();
        private readonly Label directoryHint = new Label();
        private readonly DataGridView bindings = new DataGridView
        {
            Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Color.White,
            BorderStyle = BorderStyle.None, SelectionMode = DataGridViewSelectionMode.CellSelect, MultiSelect = false,
            EnableHeadersVisualStyles = false, GridColor = Color.FromArgb(232, 237, 244), CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal
        };
        private readonly AppSettings original;
        private readonly PresetButton userPreset, thisPcPreset, documentsPreset, downloadsPreset;
        public AppSettings Result { get; private set; }
        /// <summary>Optional live registration check supplied by MainForm; returns an error message or null.</summary>
        public Func<string, string?>? GlobalHotkeyCheck { get; set; }

        public SettingsDialog(AppSettings current, bool hasTabs, bool persistent)
        {
            original = current.Copy(); Result = current.Copy();
            Text = "设置 · ExplorerTabs"; Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false;
            ClientSize = new Size(880, 640); BackColor = Color.White;

            mode.Items.AddRange(new object[] { "嵌入窗口（实验性）", "顶层窗口分组（兼容）" });
            mode.SelectedIndex = current.Mode == HostingMode.Embedded ? 0 : 1; mode.Enabled = !hasTabs;
            shortcuts.Checked = current.ShortcutsEnabled;
            wrap.Checked = current.WrapTabs; maximumRows.Value = current.MaximumTabRows;
            maximumRows.Enabled = wrap.Checked; wrap.CheckedChanged += (_, __) => maximumRows.Enabled = wrap.Checked;
            remember.Checked = current.RememberSession;
            directory.Text = FolderTarget.Display(current.NewTabDirectory);
            globalHotkey.Text = current.GlobalHotkey ?? "";
            hideToTrayOnGlobalHotkey.Checked = current.HideToTrayOnGlobalHotkey;
            globalHotkey.Enter += (_, __) => { globalHotkeyHint.Text = "请按下新的组合键；Esc 清空。"; };
            globalHotkey.Leave += (_, __) => globalHotkeyHint.Text = GlobalHotkeyHintText;
            styleHotkeyHint();
            directoryHint.Dock = DockStyle.Fill; directoryHint.ForeColor = HostTheme.MutedText; directoryHint.AutoSize = false;
            directoryHint.TextAlign = ContentAlignment.MiddleLeft; directoryHint.AutoEllipsis = true;

            userPreset = new PresetButton("用户目录");
            thisPcPreset = new PresetButton("此电脑");
            documentsPreset = new PresetButton("文档");
            downloadsPreset = new PresetButton("下载");
            var custom = new PresetButton("自定义…");
            userPreset.Click += (_, __) => SetDirectory(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            thisPcPreset.Click += (_, __) => SetDirectory("此电脑");
            documentsPreset.Click += (_, __) => SetDirectory(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            downloadsPreset.Click += (_, __) => SetDirectory(DownloadsPath());
            custom.Click += (_, __) => BrowseDirectory();
            var presetRow = new FlowLayoutPanel
            { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White };
            presetRow.Controls.AddRange(new Control[] { userPreset, thisPcPreset, documentsPreset, downloadsPreset, custom });
            directory.TextChanged += (_, __) => RefreshDirectoryState();

            var pages = BuildPages(hasTabs, persistent, presetRow);
            var nav = BuildNavigation(pages);
            var footer = BuildFooter();
            var root = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            root.Controls.Add(pages.Host); root.Controls.Add(nav); root.Controls.Add(footer);
            Controls.Add(root);
            RefreshDirectoryState();
            SelectPage(pages, 0, nav);
            DialogStyle.Apply(this);
        }

        private sealed class Pages
        {
            public Panel Host = null!;
            public Panel General = null!, Tabs = null!, Keys = null!;
            public SidebarButton GeneralNav = null!, TabsNav = null!, KeysNav = null!;
        }

        private Pages BuildPages(bool hasTabs, bool persistent, Control presetRow)
        {
            var pages = new Pages();
            pages.Host = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(26, 20, 26, 10) };

            // 常规
            var general = Page();
            Row(general, PageTitle("常规"), 32);
            Row(general, PageSubtitle(persistent
                ? "设置保存在本机，正常退出时记住窗口布局。"
                : "设置存储不可用，本次修改只在当前运行生效。", persistent ? HostTheme.MutedText : Color.Firebrick), 24);
            Gap(general, 6);
            Row(general, SectionHeader("启动与行为"), 32);
            Row(general, FormRow("挂载模式", new FieldHost(mode)), 40);
            if (hasTabs) Row(general, Hint("有打开的标签时，需先分离全部标签才能切换。", 120), 24);
            Row(general, shortcuts, 30);
            Row(general, Hint("仅当 ExplorerTabs 或当前标签位于前台时生效。", CheckTextIndent), 22);
            Row(general, remember, 30);
            Row(general, Hint("启动时提供恢复入口，不会自动重开窗口。", CheckTextIndent), 22);
            Gap(general, 14);
            Row(general, SectionHeader("新建标签窗口目录"), 32);
            Row(general, presetRow, 36);
            var pathRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Color.White };
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78));
            var pathField = new FieldHost(directory) { Dock = DockStyle.Top };
            var browse = new ActionButton("浏览…") { Dock = DockStyle.Top, Height = 30 };
            browse.Click += (_, __) => BrowseDirectory();
            pathRow.Controls.Add(pathField, 0, 0); pathRow.Controls.Add(browse, 1, 0);
            Row(general, pathRow, 38);
            Row(general, directoryHint, 24);
            Spacer(general);
            pages.General = general;

            // 标签栏
            var tabs = Page();
            Row(tabs, PageTitle("标签栏"), 32);
            Row(tabs, PageSubtitle("决定标签的换行与滚动方式。", HostTheme.MutedText), 24);
            Gap(tabs, 6);
            Row(tabs, SectionHeader("多行标签栏"), 32);
            Row(tabs, wrap, 30);
            Row(tabs, Hint("关闭时保持单行并横向滚动；开启后按窗口宽度换行，超出可见行数可纵向滚动。", CheckTextIndent), 22);
            Row(tabs, FormRow("最多可见行数", new FieldHost(maximumRows), 120), 40);
            Spacer(tabs);
            pages.Tabs = tabs;

            // 快捷键
            var keys = Page();
            Row(keys, PageTitle("快捷键"), 32);
            Row(keys, PageSubtitle("全局快捷键在任意程序生效；宿主快捷键仅在本应用前台生效。", HostTheme.MutedText), 24);
            Gap(keys, 6);
            Row(keys, SectionHeader("全局快捷键"), 32);
            Row(keys, Hint("其他程序前台时呼出；本应用前台时切回后台；留空停用。"), 22);
            var hotkeyRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Color.White };
            hotkeyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            hotkeyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            hotkeyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78));
            hotkeyRow.Controls.Add(new Label { Text = "呼出 / 切后台", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = HostTheme.Text }, 0, 0);
            hotkeyRow.Controls.Add(new FieldHost(globalHotkey) { Dock = DockStyle.Top }, 1, 0);
            var clearHotkey = new ActionButton("清除") { Dock = DockStyle.Top, Height = 30 };
            clearHotkey.Click += (_, __) => { globalHotkey.Text = ""; globalHotkey.Focus(); };
            hotkeyRow.Controls.Add(clearHotkey, 2, 0);
            Row(keys, hotkeyRow, 40);
            Row(keys, globalHotkeyHint, 22);
            Row(keys, hideToTrayOnGlobalHotkey, 30);
            Row(keys, Hint("开启后始终显示托盘图标；关闭窗口或快捷键切后台时隐藏到托盘，菜单退出项仍会退出。", CheckTextIndent), 22);
            Gap(keys, 14);
            var reset = new ActionButton("恢复默认快捷键") { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 6) };
            reset.Click += (_, __) => Fill(HostShortcutCatalog.Defaults());
            Row(keys, SectionHeader("宿主快捷键", reset), 32);
            Row(keys, Hint("点击组合可修改；空白表示禁用，重复组合不能保存。默认保留 Explorer 的 F2 重命名。"), 22);
            var gridHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(1) };
            gridHost.Paint += (_, e) => { using (var pen = new Pen(HostTheme.FieldBorder)) e.Graphics.DrawRectangle(pen, 0, 0, gridHost.Width - 1, gridHost.Height - 1); };
            gridHost.Controls.Add(bindings);
            Row(keys, gridHost, 200);
            // Keep every row accessible on small screens and at higher DPI.
            keys.Dock = DockStyle.Top; keys.AutoSize = true; keys.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            pages.Keys = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, AutoScroll = true };
            pages.Keys.Controls.Add(keys);

            pages.Host.Controls.Add(pages.General); pages.Host.Controls.Add(pages.Tabs); pages.Host.Controls.Add(pages.Keys);
            pages.Tabs.Visible = false; pages.Keys.Visible = false;
            SetupShortcutGrid();
            Fill(original.KeyBindings);
            return pages;
        }

        private Control BuildNavigation(Pages pages)
        {
            var nav = new Panel { Dock = DockStyle.Left, Width = 196, BackColor = HostTheme.Canvas, Padding = new Padding(12, 18, 12, 12) };
            var stack = new FlowLayoutPanel
            { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = HostTheme.Canvas };
            pages.GeneralNav = new SidebarButton(UiGlyph.Settings, "常规") { Width = 172 };
            pages.TabsNav = new SidebarButton(UiGlyph.TabBar, "标签栏") { Width = 172 };
            pages.KeysNav = new SidebarButton(UiGlyph.Keyboard, "快捷键") { Width = 172 };
            pages.GeneralNav.Click += (_, __) => SelectPage(pages, 0, nav);
            pages.TabsNav.Click += (_, __) => SelectPage(pages, 1, nav);
            pages.KeysNav.Click += (_, __) => SelectPage(pages, 2, nav);
            stack.Controls.AddRange(new Control[] { pages.GeneralNav, pages.TabsNav, pages.KeysNav });
            nav.Controls.Add(stack);
            return nav;
        }

        private Control BuildFooter()
        {
            var footer = new Panel { Dock = DockStyle.Bottom, Height = 64, BackColor = Color.White, Padding = new Padding(20, 16, 20, 16) };
            footer.Paint += (_, e) =>
            {
                using (var pen = new Pen(Color.FromArgb(226, 232, 240)))
                    e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
            };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 200, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Color.White };
            var cancel = new ActionButton("取消") { DialogResult = DialogResult.Cancel, Width = 90, Height = 32 };
            var save = new ActionButton("保存", true) { Width = 90, Height = 32 };
            save.Click += (_, __) => Save();
            buttons.Controls.Add(cancel); buttons.Controls.Add(save);
            footer.Controls.Add(error); footer.Controls.Add(buttons);
            AcceptButton = save; CancelButton = cancel;
            return footer;
        }

        private void SelectPage(Pages pages, int index, Control? nav)
        {
            pages.General.Visible = index == 0; pages.Tabs.Visible = index == 1; pages.Keys.Visible = index == 2;
            pages.GeneralNav.Selected = index == 0; pages.TabsNav.Selected = index == 1; pages.KeysNav.Selected = index == 2;
            if (index == 2) globalHotkeyHint.Text = GlobalHotkeyHintText;
        }

        private void SetDirectory(string value)
        {
            directory.Text = value;
            directory.Focus();
        }
        private void BrowseDirectory()
        {
            using (var picker = new FolderBrowserDialog { Description = "选择新建标签默认窗口目录", ShowNewFolderButton = false })
                if (picker.ShowDialog(this) == DialogResult.OK) directory.Text = picker.SelectedPath;
        }
        private static string DownloadsPath()
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            return Directory.Exists(path) ? path : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }
        private void RefreshDirectoryState()
        {
            string value = CurrentDirectoryValue();
            bool Matches(string preset)
            {
                try { return FolderTarget.Same(value, preset); } catch { return false; }
            }
            userPreset.Selected = Matches(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            thisPcPreset.Selected = Matches(FolderTarget.ThisPc);
            documentsPreset.Selected = Matches(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            downloadsPreset.Selected = Matches(DownloadsPath());
            string text = directory.Text.Trim();
            directoryHint.Text = "当前：" + (FolderTarget.IsThisPc(value) ? "此电脑" : (string.IsNullOrEmpty(text) ? "未设置" : text));
        }
        private string CurrentDirectoryValue()
        {
            string text = directory.Text.Trim();
            return text == "此电脑" ? FolderTarget.ThisPc : text;
        }
        private void styleHotkeyHint()
        {
            globalHotkeyHint.Dock = DockStyle.Fill; globalHotkeyHint.ForeColor = HostTheme.MutedText;
            globalHotkeyHint.AutoSize = false; globalHotkeyHint.AutoEllipsis = true;
            globalHotkeyHint.Padding = new Padding(120, 0, 0, 0);
        }

        private void SetupShortcutGrid()
        {
            bindings.Columns.Add(new DataGridViewTextBoxColumn
            { Name = "Action", HeaderText = "操作", ReadOnly = true, FillWeight = 65, SortMode = DataGridViewColumnSortMode.NotSortable });
            var chordColumn = new DataGridViewComboBoxColumn
            { Name = "Chord", HeaderText = "快捷键", FillWeight = 35, SortMode = DataGridViewColumnSortMode.NotSortable, FlatStyle = FlatStyle.Flat };
            chordColumn.Items.AddRange(HostShortcutCatalog.Choices.Cast<object>().ToArray());
            bindings.Columns.Add(chordColumn);
            bindings.RowTemplate.Height = 28; bindings.ColumnHeadersHeight = 30;
            bindings.ColumnHeadersDefaultCellStyle.BackColor = HostTheme.Canvas;
            bindings.ColumnHeadersDefaultCellStyle.ForeColor = HostTheme.Text;
            bindings.DefaultCellStyle.BackColor = Color.White;
            bindings.DefaultCellStyle.ForeColor = HostTheme.Text;
            bindings.DefaultCellStyle.SelectionBackColor = Color.FromArgb(232, 240, 253);
            bindings.DefaultCellStyle.SelectionForeColor = HostTheme.Text;
            bindings.DataError += (_, e) => { error.Text = "请选择有效快捷键。"; e.ThrowException = false; };
        }
        private void Fill(System.Collections.Generic.IReadOnlyList<HostShortcut> values)
        {
            bindings.Rows.Clear();
            foreach (var binding in values)
            {
                int row = bindings.Rows.Add(HostShortcutCatalog.Name(binding.Command), binding.Chord);
                bindings.Rows[row].Tag = binding.Command;
            }
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (!globalHotkey.Focused) return base.ProcessCmdKey(ref msg, keyData);
            var key = keyData & Keys.KeyCode;
            if (key == Keys.Escape) { globalHotkey.Text = ""; return true; }
            if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin)
                return true;
            int modifiers = 0;
            if ((keyData & Keys.Control) != 0) modifiers |= GlobalHotkeyDefinition.Control;
            if ((keyData & Keys.Alt) != 0) modifiers |= GlobalHotkeyDefinition.Alt;
            if ((keyData & Keys.Shift) != 0) modifiers |= GlobalHotkeyDefinition.Shift;
            string chord = GlobalHotkeyDefinition.FromVirtualKey((int)key, modifiers);
            if (chord.Length > 0 && GlobalHotkeyDefinition.IsValid(chord)) globalHotkey.Text = chord;
            return true;
        }
        private void Save()
        {
            try
            {
                bindings.EndEdit();
                var result = original.Copy();
                result.Mode = mode.SelectedIndex == 0 ? HostingMode.Embedded : HostingMode.Grouped;
                result.ShortcutsEnabled = shortcuts.Checked;
                result.NewTabDirectory = FolderTarget.Normalize(CurrentDirectoryValue());
                result.WrapTabs = wrap.Checked; result.MaximumTabRows = (int)maximumRows.Value; result.RememberSession = remember.Checked;
                result.KeyBindings = bindings.Rows.Cast<DataGridViewRow>()
                    .Select(row => new HostShortcut { Command = (HostCommand)row.Tag, Chord = (string)row.Cells[1].Value }).ToList();
                HostShortcutCatalog.Validate(result.KeyBindings);
                string chord = GlobalHotkeyDefinition.Normalize(globalHotkey.Text);
                if (GlobalHotkeyDefinition.Conflicts(chord, result.KeyBindings))
                    throw new ArgumentException("全局快捷键不能与宿主快捷键重复。");
                if (chord.Length > 0 && GlobalHotkeyCheck != null)
                {
                    string? issue = GlobalHotkeyCheck(chord);
                    if (!string.IsNullOrEmpty(issue)) throw new ArgumentException(issue);
                }
                result.GlobalHotkey = chord.Length == 0 ? null : chord;
                result.HideToTrayOnGlobalHotkey = hideToTrayOnGlobalHotkey.Checked;
                Result = result; DialogResult = DialogResult.OK;
            }
            catch (Exception issue) when (issue is ArgumentException || issue is InvalidDataException || issue is NotSupportedException || issue is PathTooLongException)
            { error.Text = issue.Message; }
        }

        private static TableLayoutPanel Page()
        {
            var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 0, BackColor = Color.White };
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return page;
        }
        private static void Row(TableLayoutPanel page, Control control, int height)
        {
            control.Dock = DockStyle.Fill; control.Margin = Padding.Empty;
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            page.Controls.Add(control, 0, page.RowCount++);
        }
        private static void Spacer(TableLayoutPanel page)
        { page.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); page.RowCount++; }
        private static void Gap(TableLayoutPanel page, int height) =>
            Row(page, new Panel { BackColor = Color.White }, height);
        private static TableLayoutPanel FormRow(string labelText, Control field, int fieldWidth = 0)
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Color.White };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.Controls.Add(new Label { Text = labelText, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = HostTheme.Text }, 0, 0);
            field.Margin = Padding.Empty;
            if (fieldWidth > 0)
            {
                field.Dock = DockStyle.None;
                field.Anchor = AnchorStyles.Left | AnchorStyles.Top;
                field.Width = fieldWidth; field.Height = 30;
            }
            else field.Dock = DockStyle.Top;
            row.Controls.Add(field, 1, 0);
            return row;
        }
        private Label PageTitle(string text) => new Label
        {
            Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = HostTheme.Text,
            Font = new Font(Font.FontFamily, 14F, FontStyle.Bold)
        };
        private static Label PageSubtitle(string text, Color color) => new Label
        {
            Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = color,
            BackColor = Color.White, AutoSize = false, AutoEllipsis = true
        };
        private static Label Hint(string text, int indent = 0) => new Label
        {
            Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = HostTheme.MutedText,
            BackColor = Color.White, AutoSize = false, AutoEllipsis = true, Padding = new Padding(indent, 0, 0, 0)
        };
        private Control SectionHeader(string text, Control? action = null)
        {
            int columns = action == null ? 1 : 2;
            var panel = new TableLayoutPanel
            { Dock = DockStyle.Fill, ColumnCount = columns, RowCount = 2, BackColor = Color.White, Margin = Padding.Empty };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            if (action != null) panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 138));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 1));
            panel.Controls.Add(new Label
            {
                Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = HostTheme.Text,
                BackColor = Color.White, Padding = new Padding(0, 0, 0, 6),
                Font = new Font(Font.FontFamily, 10.5F, FontStyle.Bold)
            }, 0, 0);
            if (action != null)
            {
                action.Dock = DockStyle.Fill;
                action.Margin = new Padding(0, 0, 0, 5);
                panel.Controls.Add(action, 1, 0);
            }
            var rule = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(226, 232, 240), Margin = Padding.Empty };
            panel.Controls.Add(rule, 0, 1);
            panel.SetColumnSpan(rule, columns);
            return panel;
        }
    }
}
