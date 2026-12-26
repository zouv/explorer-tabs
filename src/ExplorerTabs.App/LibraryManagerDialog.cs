using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ExplorerTabs.Core;

namespace ExplorerTabs.App
{
    /// <summary>收藏与标签组管理：目录与标签组的集中管理。
    /// Edits stay in a private copy; the host validates and persists Result only after Save/Open.
    /// The dialog never navigates, closes or otherwise touches Explorer windows.</summary>
    internal sealed class LibraryManagerDialog : ShellDialog
    {
        private readonly WorkspaceLibrary library;
        private readonly IReadOnlyList<TabDirectoryChoice> openTabs;
        private readonly ListView favorites = new ListView();
        private readonly ListView groups = new ListView();
        private readonly ListView groupTabs = new ListView();
        private readonly Label status = new Label();
        private readonly ActionButton openFavorite = new ActionButton("打开为新标签", true) { Width = 118, Height = 30 };
        private readonly ActionButton renameFavorite = new ActionButton("重命名…") { Width = 92, Height = 30 };
        private readonly ActionButton removeFavorite = new ActionButton("删除收藏") { Width = 82, Height = 30 };
        private readonly ActionButton openGroup = new ActionButton("追加打开", true) { Width = 112, Height = 30 };
        private readonly ActionButton renameGroup = new ActionButton("重命名…") { Width = 92, Height = 30 };
        private readonly ActionButton removeGroup = new ActionButton("删除标签组") { Width = 112, Height = 30 };
        private readonly ActionButton addGroupTab = new ActionButton("添加窗口目录…") { Width = 122, Height = 30 };
        private readonly ActionButton editGroupTab = new ActionButton("编辑窗口目录…") { Width = 122, Height = 30 };
        private readonly ActionButton renameGroupTab = new ActionButton("重命名…") { Width = 80, Height = 30 };
        private readonly ActionButton save = new ActionButton("保存", true) { Width = 90, Height = 30 };
        private readonly ActionButton cancel = new ActionButton("取消") { DialogResult = DialogResult.Cancel, Width = 90, Height = 30 };
        private const int GroupTabDeleteColumn = 2;
        private int deleteHoverIndex = -1;

        public WorkspaceLibrary Result { get; private set; }
        public bool Dirty { get; private set; }
        public FolderBookmark? FavoriteToOpen { get; private set; }
        public SavedWorkspace? GroupToOpen { get; private set; }

        public LibraryManagerDialog(WorkspaceLibrary current) : this(current, Array.Empty<TabDirectoryChoice>()) { }

        public LibraryManagerDialog(WorkspaceLibrary current, IReadOnlyList<TabDirectoryChoice> openTabs)
        {
            library = current.Copy();
            this.openTabs = openTabs ?? Array.Empty<TabDirectoryChoice>();
            Result = current.Copy();
            Text = "管理收藏与标签组";
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false;
            ClientSize = new Size(940, 548);
            BackColor = Color.White;

            var pages = new TabControl { Dock = DockStyle.Fill };
            pages.TabPages.Add(BuildFavoritesPage());
            pages.TabPages.Add(BuildGroupsPage());

            var outer = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14, 12, 14, 10), ColumnCount = 1, RowCount = 3, BackColor = Color.White };
            outer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            status.Dock = DockStyle.Fill; status.AutoEllipsis = true; status.ForeColor = Color.FromArgb(108, 122, 143);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Color.White };
            save.Click += (_, __) => { Result = library.Copy(); DialogResult = DialogResult.OK; };
            buttons.Controls.AddRange(new Control[] { cancel, save });
            outer.Controls.Add(pages, 0, 0); outer.Controls.Add(status, 0, 1); outer.Controls.Add(buttons, 0, 2);
            Controls.Add(outer);
            AcceptButton = save; CancelButton = cancel;
            RefreshFavorites(); RefreshGroups(); RefreshGroupTabs(); UpdateStatus();
            DialogStyle.Apply(this);
        }

        private TabPage BuildFavoritesPage()
        {
            var page = new TabPage("收藏窗口目录") { Padding = new Padding(12, 10, 12, 10), BackColor = Color.White };
            ConfigureList(favorites, "收藏窗口目录");
            favorites.Columns.Add("名称", 220);
            favorites.Columns.Add("窗口目录", 520);
            favorites.DoubleClick += (_, __) => OpenSelectedFavorite();
            favorites.SelectedIndexChanged += (_, __) => UpdateFavoriteButtons();
            EnableReorder(favorites, MoveFavorite);
            openFavorite.Click += (_, __) => OpenSelectedFavorite();
            renameFavorite.Click += (_, __) => RenameSelectedFavorite();
            removeFavorite.Click += (_, __) => RemoveSelectedFavorite();
            var add = new ActionButton("收藏窗口目录…") { Width = 132, Height = 30 };
            add.Click += (_, __) => AddFavorite();
            var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Color.White };
            actions.Controls.AddRange(new Control[] { openFavorite, renameFavorite, removeFavorite, add });
            var note = new Label
            {
                Dock = DockStyle.Top, Height = 26, ForeColor = Color.FromArgb(91, 104, 123),
                Text = "双击条目或点击“打开为新标签”可打开；拖动条目可调整收藏菜单顺序；如有修改，会一并保存。"
            };
            page.Controls.Add(favorites); page.Controls.Add(actions); page.Controls.Add(note);
            return page;
        }

        private TabPage BuildGroupsPage()
        {
            var page = new TabPage("标签组") { Padding = new Padding(12, 10, 12, 10), BackColor = Color.White };
            ConfigureList(groups, "标签组");
            groups.Columns.Add("名称", 180);
            groups.Columns.Add("标签数", 80);
            groups.DoubleClick += (_, __) => OpenSelectedGroup();
            groups.SelectedIndexChanged += (_, __) => { UpdateGroupButtons(); RefreshGroupTabs(); };
            EnableReorder(groups, MoveGroup);
            openGroup.Click += (_, __) => OpenSelectedGroup();
            renameGroup.Click += (_, __) => RenameSelectedGroup();
            removeGroup.Click += (_, __) => RemoveSelectedGroup();
            ConfigureList(groupTabs, "标签组内容");
            groupTabs.Columns.Add("别名", 120);
            groupTabs.Columns.Add("窗口目录", 366);
            groupTabs.Columns.Add("", 36);
            groupTabs.OwnerDraw = true;
            groupTabs.DrawColumnHeader += (_, e) => e.DrawDefault = true;
            groupTabs.DrawSubItem += DrawGroupTabSubItem;
            groupTabs.SelectedIndexChanged += (_, __) => UpdateGroupTabButtons();
            groupTabs.MouseDoubleClick += (_, e) => { if (DeleteColumnIndexAt(e.Location) < 0) RenameSelectedGroupTab(); };
            groupTabs.MouseMove += (_, e) => UpdateDeleteHover(e.Location);
            groupTabs.MouseLeave += (_, __) => UpdateDeleteHover(new Point(-1, -1));
            groupTabs.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left && e.Clicks == 1) { int index = DeleteColumnIndexAt(e.Location); if (index >= 0) RemoveGroupTabAt(index); } };
            groupTabs.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Delete || groupTabs.SelectedIndices.Count == 0) return;
                RemoveGroupTabAt(groupTabs.SelectedIndices[0]); e.Handled = true; e.SuppressKeyPress = true;
            };
            EnableReorder(groupTabs, MoveGroupTab);
            addGroupTab.Click += (_, __) => AddGroupTab();
            editGroupTab.Click += (_, __) => ChangeSelectedGroupTabDirectory();
            renameGroupTab.Click += (_, __) => RenameSelectedGroupTab();
            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Color.White };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 330));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.Controls.Add(SplitPane(groups, new Control[] { openGroup, renameGroup, removeGroup }), 0, 0);
            body.Controls.Add(SplitPane(groupTabs, new Control[] { addGroupTab, editGroupTab, renameGroupTab }), 1, 0);
            var note = new Label
            {
                Dock = DockStyle.Top, Height = 26, ForeColor = Color.FromArgb(91, 104, 123),
                Text = "左侧选择标签组并拖动排序；右侧可添加 / 编辑窗口目录、重命名别名，拖动调整顺序，行尾 × 删除组内标签。双击组名追加打开。"
            };
            page.Controls.Add(body); page.Controls.Add(note);
            return page;
        }

        private static Panel SplitPane(Control list, Control[] actions)
        {
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Color.White };
            row.Controls.AddRange(actions);
            var pane = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            pane.Controls.Add(list); pane.Controls.Add(row);
            return pane;
        }

        private static void ConfigureList(ListView list, string accessibleName)
        {
            list.Dock = DockStyle.Fill;
            list.View = View.Details; list.FullRowSelect = true; list.MultiSelect = false;
            list.BorderStyle = BorderStyle.FixedSingle; list.ShowItemToolTips = true;
            list.HideSelection = false; list.AccessibleName = accessibleName;
        }

        private FolderBookmark? SelectedFavorite() =>
            favorites.SelectedItems.Count == 0 ? null : favorites.SelectedItems[0].Tag as FolderBookmark;

        private SavedWorkspace? SelectedGroup() =>
            groups.SelectedItems.Count == 0 ? null : groups.SelectedItems[0].Tag as SavedWorkspace;

        private WorkspaceTab? SelectedGroupTab() =>
            groupTabs.SelectedItems.Count == 0 ? null : groupTabs.SelectedItems[0].Tag as WorkspaceTab;

        private void RefreshFavorites(string? selectId = null)
        {
            favorites.BeginUpdate();
            try
            {
                favorites.Items.Clear();
                foreach (var favorite in library.Favorites)
                {
                    var item = new ListViewItem(favorite.Name) { Tag = favorite, ToolTipText = FolderTarget.Display(favorite.Directory) };
                    item.SubItems.Add(FolderTarget.Display(favorite.Directory));
                    favorites.Items.Add(item);
                    if (favorite.Id == selectId) item.Selected = true;
                }
            }
            finally { favorites.EndUpdate(); }
            UpdateFavoriteButtons();
        }

        private void RefreshGroups(string? selectId = null)
        {
            groups.BeginUpdate();
            try
            {
                groups.Items.Clear();
                foreach (var group in library.Groups)
                {
                    var item = new ListViewItem(group.Name) { Tag = group, ToolTipText = group.Name + " · " + group.Tabs.Count + " 个标签" };
                    item.SubItems.Add(group.Tabs.Count + " 个标签");
                    groups.Items.Add(item);
                    if (group.Id == selectId) item.Selected = true;
                }
            }
            finally { groups.EndUpdate(); }
            UpdateGroupButtons();
        }

        private void UpdateFavoriteButtons()
        {
            bool selected = SelectedFavorite() != null;
            openFavorite.Enabled = renameFavorite.Enabled = removeFavorite.Enabled = selected;
        }

        private void UpdateGroupButtons()
        {
            bool selected = SelectedGroup() != null;
            openGroup.Enabled = renameGroup.Enabled = removeGroup.Enabled = selected;
        }

        private void RefreshGroupTabs(WorkspaceTab? select = null)
        {
            var group = SelectedGroup();
            deleteHoverIndex = -1;
            groupTabs.Cursor = Cursors.Default;
            groupTabs.BeginUpdate();
            try
            {
                groupTabs.Items.Clear();
                if (group != null)
                    for (int i = 0; i < group.Tabs.Count; i++)
                    {
                        var tab = group.Tabs[i];
                        var item = new ListViewItem(string.IsNullOrEmpty(tab.Alias) ? "（无别名）" : tab.Alias)
                        { Tag = tab, ToolTipText = FolderTarget.Display(tab.Directory) };
                        item.SubItems.Add(FolderTarget.Display(tab.Directory));
                        item.SubItems.Add(""); // delete column: DrawSubItem only runs for existing subitems
                        if (i == group.ActiveIndex) item.ForeColor = Color.FromArgb(31, 86, 183);
                        groupTabs.Items.Add(item);
                        if (ReferenceEquals(tab, select)) item.Selected = true;
                    }
            }
            finally { groupTabs.EndUpdate(); }
            UpdateGroupTabButtons();
        }

        private void UpdateGroupTabButtons()
        {
            var group = SelectedGroup();
            var tab = SelectedGroupTab();
            bool selected = group != null && tab != null && group.Tabs.Contains(tab);
            editGroupTab.Enabled = renameGroupTab.Enabled = selected;
            addGroupTab.Enabled = group != null && group.Tabs.Count < 100;
        }

        private void UpdateStatus() =>
            status.Text = Dirty ? "有未保存的修改；保存或打开条目会保存修改，取消则放弃。" : "双击条目可打开；保存或打开时提交修改，取消则放弃。";

        private void MarkDirty() { Dirty = true; UpdateStatus(); }

        private void OpenSelectedFavorite()
        {
            var favorite = SelectedFavorite();
            if (favorite == null) return;
            FavoriteToOpen = favorite.Copy();
            Result = library.Copy();
            DialogResult = DialogResult.OK;
        }

        private void RenameSelectedFavorite()
        {
            var favorite = SelectedFavorite();
            if (favorite == null) return;
            string? name = AskName("重命名收藏窗口目录", favorite.Name);
            if (name == null) return;
            favorite.Name = name; MarkDirty(); RefreshFavorites(favorite.Id);
        }

        private void RemoveSelectedFavorite()
        {
            var favorite = SelectedFavorite();
            if (favorite == null) return;
            library.Favorites.Remove(favorite); MarkDirty(); RefreshFavorites();
        }

        private void AddFavorite()
        {
            if (library.Favorites.Count >= 100) { status.Text = "最多收藏 100 个窗口目录。"; return; }
            string? path = PickDirectory("收藏窗口目录", "", openTabs);
            if (path == null) return;
            if (library.Favorites.Any(f => FolderTarget.Same(f.Directory, path)))
            { status.Text = "该窗口目录已在收藏中。"; return; }
            string? name = AskName("收藏名称", SuggestedName(path));
            if (name == null) return;
            var favorite = new FolderBookmark { Name = name, Directory = path };
            library.Favorites.Add(favorite); MarkDirty(); RefreshFavorites(favorite.Id);
        }

        private void OpenSelectedGroup()
        {
            var group = SelectedGroup();
            if (group == null) return;
            GroupToOpen = group.Copy();
            Result = library.Copy();
            DialogResult = DialogResult.OK;
        }

        private void RenameSelectedGroup()
        {
            var group = SelectedGroup();
            if (group == null) return;
            string? name = AskName("重命名标签组", group.Name);
            if (name == null) return;
            group.Name = name; MarkDirty(); RefreshGroups(group.Id);
        }

        private void RemoveSelectedGroup()
        {
            var group = SelectedGroup();
            if (group == null) return;
            library.Groups.Remove(group); MarkDirty(); RefreshGroups();
        }

        private string? PickDirectory(string title, string initialPath = "", IReadOnlyList<TabDirectoryChoice>? choices = null)
        {
            using (var dialog = new DirectoryInputDialog(title, initialPath, choices ?? Array.Empty<TabDirectoryChoice>()))
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.Directory : null;
        }

        private void AddGroupTab()
        {
            var group = SelectedGroup();
            if (group == null) return;
            if (group.Tabs.Count >= 100) { status.Text = "每个标签组最多 100 个标签。"; return; }
            string? path = PickDirectory("添加窗口目录", "", openTabs);
            if (path == null) return;
            if (group.Tabs.Any(t => FolderTarget.Same(t.Directory, path))) { status.Text = "该窗口目录已在标签组中。"; return; }
            string? alias = AskName("标签别名", SuggestedName(path));
            if (alias == null) return;
            var added = new WorkspaceTab { Directory = path, Alias = alias };
            group.Tabs.Add(added); MarkDirty(); RefreshGroups(group.Id); RefreshGroupTabs(added);
        }

        private void ChangeSelectedGroupTabDirectory()
        {
            var group = SelectedGroup();
            var tab = SelectedGroupTab();
            if (group == null || tab == null) return;
            string? path = PickDirectory("编辑窗口目录", tab.Directory, openTabs);
            if (path == null) return;
            if (group.Tabs.Any(t => !ReferenceEquals(t, tab) && FolderTarget.Same(t.Directory, path))) { status.Text = "该窗口目录已在标签组中。"; return; }
            tab.Directory = path; MarkDirty(); RefreshGroupTabs(tab);
        }

        private void RenameSelectedGroupTab()
        {
            var tab = SelectedGroupTab();
            if (tab == null) return;
            string? alias = AskName("编辑标签别名", tab.Alias ?? SuggestedName(tab.Directory));
            if (alias == null) return;
            tab.Alias = alias; MarkDirty(); RefreshGroupTabs(tab);
        }

        private void MoveFavorite(int from, int to)
        {
            if (from < 0 || from >= library.Favorites.Count || to < 0 || to >= library.Favorites.Count || from == to) return;
            var favorite = library.Favorites[from];
            library.Favorites.RemoveAt(from); library.Favorites.Insert(to, favorite);
            MarkDirty(); RefreshFavorites(favorite.Id);
        }

        private void MoveGroup(int from, int to)
        {
            if (from < 0 || from >= library.Groups.Count || to < 0 || to >= library.Groups.Count || from == to) return;
            var group = library.Groups[from];
            library.Groups.RemoveAt(from); library.Groups.Insert(to, group);
            MarkDirty(); RefreshGroups(group.Id);
        }

        private void MoveGroupTab(int from, int to)
        {
            var group = SelectedGroup();
            if (group == null || from < 0 || from >= group.Tabs.Count || to < 0 || to >= group.Tabs.Count || from == to) return;
            var tab = group.Tabs[from];
            group.Tabs.RemoveAt(from); group.Tabs.Insert(to, tab);
            int active = group.ActiveIndex;
            if (active == from) active = to;
            else if (from < active && to >= active) active--;
            else if (from > active && to <= active) active++;
            group.ActiveIndex = active;
            MarkDirty(); RefreshGroupTabs(tab);
        }

        private void RemoveGroupTabAt(int index)
        {
            var group = SelectedGroup();
            if (group == null || index < 0 || index >= group.Tabs.Count) return;
            if (group.Tabs.Count <= 1) { status.Text = "标签组至少保留 1 个标签。"; return; }
            group.Tabs.RemoveAt(index);
            if (group.ActiveIndex > index) group.ActiveIndex--;
            else if (group.ActiveIndex == index) group.ActiveIndex = Math.Min(index, group.Tabs.Count - 1);
            MarkDirty(); RefreshGroups(group.Id); RefreshGroupTabs();
        }

        /// <summary>ListView has no per-row buttons: draw a delete glyph in the last column and hit-test it.</summary>
        private int DeleteColumnIndexAt(Point location)
        {
            var hit = groupTabs.HitTest(location);
            if (hit.Item == null || hit.SubItem == null) return -1;
            return hit.Item.SubItems.IndexOf(hit.SubItem) == GroupTabDeleteColumn ? hit.Item.Index : -1;
        }

        private void UpdateDeleteHover(Point location)
        {
            int hover = location.X < 0 ? -1 : DeleteColumnIndexAt(location);
            if (hover == deleteHoverIndex) return;
            int previous = deleteHoverIndex; deleteHoverIndex = hover;
            if (previous >= 0 && previous < groupTabs.Items.Count) groupTabs.Invalidate(groupTabs.Items[previous].Bounds);
            if (hover >= 0 && hover < groupTabs.Items.Count) groupTabs.Invalidate(groupTabs.Items[hover].Bounds);
            groupTabs.Cursor = hover >= 0 ? Cursors.Hand : Cursors.Default;
        }

        private void DrawGroupTabSubItem(object? sender, DrawListViewSubItemEventArgs e)
        {
            // Let the native control paint text, selection and focus for ordinary cells.
            // Only the delete column needs a custom glyph.
            if (e.ColumnIndex != GroupTabDeleteColumn) { e.DrawDefault = true; return; }
            using (var brush = new SolidBrush(e.Item.Selected ? SystemColors.Highlight : groupTabs.BackColor))
                e.Graphics.FillRectangle(brush, e.Bounds);
            DrawGroupTabDelete(e);
        }

        private void DrawGroupTabDelete(DrawListViewSubItemEventArgs e)
        {
            bool hover = e.ItemIndex == deleteHoverIndex;
            if (hover)
            {
                using (var brush = new SolidBrush(Color.FromArgb(252, 232, 234)))
                using (var path = HostTheme.Round(new RectangleF(e.Bounds.X + 4, e.Bounds.Y + 2, e.Bounds.Width - 8, e.Bounds.Height - 4), 4))
                    e.Graphics.FillPath(brush, path);
            }
            int size = (int)(16 * DeviceDpi / 96F);
            var glyph = new Rectangle(e.Bounds.X + (e.Bounds.Width - size) / 2, e.Bounds.Y + (e.Bounds.Height - size) / 2, size, size);
            HostTheme.Glyph(e.Graphics, UiGlyph.Close, glyph, hover ? Color.FromArgb(190, 48, 64) :
                e.Item.Selected ? SystemColors.HighlightText : HostTheme.MutedText);
        }

        private static void EnableReorder(ListView list, Action<int, int> move)
        {
            int source = -1;
            list.AllowDrop = true;
            list.ItemDrag += (_, e) =>
            {
                if (!(e.Item is ListViewItem dragged)) return;
                source = dragged.Index;
                try { list.DoDragDrop(dragged, DragDropEffects.Move); }
                finally { source = -1; list.InsertionMark.Index = -1; }
            };
            list.DragOver += (_, e) =>
            {
                if (source < 0 || !e.Data.GetDataPresent(typeof(ListViewItem))) { e.Effect = DragDropEffects.None; return; }
                e.Effect = DragDropEffects.Move;
                int target = DropTargetIndex(list, list.PointToClient(new Point(e.X, e.Y)));
                list.InsertionMark.AppearsAfterItem = target >= list.Items.Count;
                list.InsertionMark.Index = target >= list.Items.Count ? list.Items.Count - 1 : target;
            };
            list.DragLeave += (_, __) => list.InsertionMark.Index = -1;
            list.DragDrop += (_, e) =>
            {
                int from = source; source = -1; list.InsertionMark.Index = -1;
                if (from < 0) return;
                int target = DropTargetIndex(list, list.PointToClient(new Point(e.X, e.Y)));
                if (target > from) target--;
                if (target != from) move(from, target);
            };
        }

        private static int DropTargetIndex(ListView list, Point location)
        {
            var hit = list.HitTest(location);
            if (hit.Item == null)
                return list.Items.Count > 0 && location.Y >= list.Items[0].Bounds.Top ? list.Items.Count : 0;
            var bounds = hit.Item.Bounds;
            return hit.Item.Index + (location.Y > bounds.Top + bounds.Height / 2 ? 1 : 0);
        }

        private string? AskName(string title, string value)
        {
            using (var dialog = new RenameTabDialog(value, title))
                return dialog.ShowDialog(this) == DialogResult.OK ? TabManagementPolicy.NormalizeTitle(dialog.TabTitle) : null;
        }

        private static string SuggestedName(string path)
        {
            string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string name = Path.GetFileName(trimmed);
            return string.IsNullOrEmpty(name) ? path : name;
        }
    }
}
