using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ExplorerTabs.Core;

namespace ExplorerTabs.Tests
{
    internal static partial class Program
    {
        private sealed class RecentStoreFake : IRecentWindowStore
        {
            public RecentWindowHistory Value = new RecentWindowHistory();
            public int Saves;
            public bool Fail;
            public RecentWindowHistory? Read() => Value.Copy();
            public void Save(RecentWindowHistory history)
            {
                if (Fail) throw new IOException("fake recent history disk error");
                Saves++; Value = history.Copy();
            }
        }

        private static void RecentWindowHistoryTests()
        {
            string directory = Path.Combine(Path.GetTempPath(), "ExplorerTabs-recent-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var history = new RecentWindowHistory();
                var t0 = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);
                Check(RecentWindowHistory.Record(history, @"C:\A", "别名 A", t0) &&
                    RecentWindowHistory.Record(history, @"D:\B", null, t0.AddMinutes(1)),
                    "recent history records opened window directories");
                Check(history.Entries.Select(e => e.Directory).SequenceEqual(new[] { @"D:\B", @"C:\A" }),
                    "recent history keeps the most recently opened directory first");
                RecentWindowHistory.Record(history, @"c:\a", null, t0.AddMinutes(2));
                Check(history.Entries.Count == 2 && history.Entries[0].Directory == @"c:\a" && history.Entries[0].Alias == "别名 A" &&
                    history.Entries[1].Directory == @"D:\B",
                    "re-recording a directory moves it to the front, ignores case and keeps an existing alias");
                RecentWindowHistory.Record(history, @"C:\A", "新别名", t0.AddMinutes(3));
                Check(history.Entries[0].Alias == "新别名" && history.Entries.Count == 2,
                    "recording the same directory with a new alias updates the entry instead of duplicating it");
                for (int i = 0; i < 105; i++)
                    RecentWindowHistory.Record(history, @"E:\N" + i, null, t0.AddMinutes(10 + i));
                Check(history.Entries.Count == RecentWindowHistory.MaxEntries && history.Entries[0].Directory == @"E:\N104" &&
                    history.Entries.Last().Directory == @"E:\N5",
                    "recent history is capped to the newest 100 entries");
                RecentWindowHistory.Validate(history);
                Check(Throws(() => RecentWindowHistory.Validate(new RecentWindowHistory
                    {
                        Entries = new List<RecentWindowEntry>
                        {
                            new RecentWindowEntry { Directory = @"C:\Dup", OpenedUtcTicks = 1 },
                            new RecentWindowEntry { Directory = @"c:\dup", OpenedUtcTicks = 2 }
                        }
                    })) is InvalidDataException, "duplicate recent window directories are rejected as corrupt");
                Check(Throws(() => RecentWindowHistory.Validate(new RecentWindowHistory { Version = 2 })) is InvalidDataException,
                    "unsupported recent history versions are rejected without overwriting");

                string file = Path.Combine(directory, "recent-windows.json");
                var store = new RecentWindowStore(file);
                var saved = new RecentWindowHistory();
                RecentWindowHistory.Record(saved, @"C:\Store", "存档", t0);
                store.Save(saved);
                var loaded = store.Read();
                Check(loaded != null && loaded.Entries.Count == 1 && loaded.Entries[0].Directory == @"C:\Store" &&
                    loaded.Entries[0].Alias == "存档" && loaded.Entries[0].OpenedUtcTicks == t0.Ticks,
                    "recent window history round-trips through the atomic JSON store");
                File.WriteAllText(file, "{broken");
                Check(Throws(() => store.Read()) != null, "corrupt recent history is reported instead of silently replaced");
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        }

        private static void CrashDiagnosticTests()
        {
            string directory = Path.Combine(Path.GetTempPath(), "ExplorerTabs-crash-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var log = new AppLog(Path.Combine(directory, "host.log"));
                log.Write("before crash marker");
                var programType = Assembly.Load("ExplorerTabs").GetType("ExplorerTabs.App.Program", true)!;
                var writeCrash = programType.GetMethod("WriteCrashReport", BindingFlags.NonPublic | BindingFlags.Static)!;
                writeCrash.Invoke(null, new object?[] { directory, log, "test fatal header", new InvalidOperationException("boom-marker") });
                string crash = File.ReadAllText(Path.Combine(directory, "crash.log"));
                Check(crash.Contains("test fatal header") && crash.Contains("boom-marker") &&
                    crash.Contains("before crash marker") && crash.Contains("host.log tail"),
                    "crash report captures the exception and the recent host.log tail");

                var checkAbnormal = programType.GetMethod("CheckPreviousRunAbnormal", BindingFlags.NonPublic | BindingFlags.Static)!;
                string marker = Path.Combine(directory, "running.state");
                using (var process = System.Diagnostics.Process.GetCurrentProcess())
                {
                    long started = process.StartTime.ToUniversalTime().Ticks;
                    File.WriteAllLines(marker, new[] { process.Id.ToString(), started.ToString() });
                    Check(!(bool)checkAbnormal.Invoke(null, new object[] { directory, log })!,
                        "matching live run marker is not reported as an abnormal exit");
                    File.WriteAllLines(marker, new[] { process.Id.ToString(), (started + 1).ToString() });
                    Check((bool)checkAbnormal.Invoke(null, new object[] { directory, log })!,
                        "stale run marker is reported as an abnormal previous exit");
                }
                File.Delete(marker);
                Check(!(bool)checkAbnormal.Invoke(null, new object[] { directory, log })!,
                    "missing run marker is treated as a clean previous exit");
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        }

        private static void RecentWindowsUiTests(string directory)
        {
            var entries = new List<RecentWindowEntry>
            {
                new RecentWindowEntry { Directory = @"C:\Old", Alias = "旧窗口", OpenedUtcTicks = new DateTime(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc).Ticks },
                new RecentWindowEntry { Directory = @"D:\New", OpenedUtcTicks = new DateTime(2026, 12, 28, 11, 0, 0, DateTimeKind.Utc).Ticks },
                new RecentWindowEntry { Directory = @"E:\Mid", Alias = "中间", OpenedUtcTicks = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc).Ticks }
            };
            var dialogType = Assembly.Load("ExplorerTabs").GetType("ExplorerTabs.App.RecentWindowsDialog", true)!;
            using (var dialog = (Form)Activator.CreateInstance(dialogType, entries, 2)!)
            {
                MakeHidden(dialog);
                var list = UiField<ListView>(dialog, "list");
                Check(list.CheckBoxes && list.Items.Count == 3 && list.Items[0].SubItems[1].Text == @"D:\New" &&
                    list.Items[1].Text == "中间" && list.Items[2].Text == "旧窗口",
                    "recent windows dialog lists newest first with alias, directory and time columns");
                Check(UiField<Button>(dialog, "selectAll").Enabled && !UiField<Button>(dialog, "restore").Enabled,
                    "recent windows dialog keeps restore disabled until something is checked");
                UiField<Button>(dialog, "selectAll").PerformClick();
                Check(list.Items.Cast<ListViewItem>().Count(i => i.Checked) == 2 &&
                    UiField<Label>(dialog, "status").Text.Contains("2"),
                    "recent dialog select-all honors remaining 100-tab slots");
                list.Items[2].Checked = true;
                Check(!UiField<Button>(dialog, "restore").Enabled && UiField<Label>(dialog, "status").Text.Contains("100"),
                    "selecting more than the remaining capacity disables restore and explains the limit");
                list.Items[2].Checked = false;
                UiField<Button>(dialog, "restore").PerformClick();
                var selected = (IReadOnlyList<RecentWindowEntry>)dialogType.GetProperty("SelectedEntries")!.GetValue(dialog)!;
                Check(dialog.DialogResult == DialogResult.OK && selected.Count == 2 && selected[0].Directory == @"D:\New" &&
                    selected[1].Directory == @"E:\Mid" && selected[1].Alias == "中间",
                    "recent dialog returns checked directories in displayed order with aliases preserved");
            }
            using (var empty = (Form)Activator.CreateInstance(dialogType, new List<RecentWindowEntry>(), 100)!)
            {
                MakeHidden(empty);
                var list = UiField<ListView>(empty, "list");
                Check(list.Items.Count == 0 && !UiField<Button>(empty, "restore").Enabled &&
                    !UiField<Button>(empty, "selectAll").Enabled && UiField<Label>(empty, "status").Text.Contains("暂无"),
                    "empty recent history dialog shows an explicit empty state");
            }

            var api = new FakeWindows(); api.Alive.Add(5); api.Alive.Add(6); api.Alive.Add(7); api.Alive.Add(8);
            var host = new HostController(api, new FakeStore(), new TestCloser());
            var service = new WorkspaceService { NextHandle = 5 };
            var store = new WorkspaceStore();
            var recentStore = new RecentStoreFake();
            using (var form = WorkspaceForm(host, service, directory, store))
            {
                MainType.GetMethod("ConfigureRecentWindows")!.Invoke(form, new object?[] { recentStore, new RecentWindowHistory() });
                using (var menu = MakeMenu(form, "CreateSessionMenu"))
                    Check(!MenuItem(menu, "最近打开的窗口…").Enabled &&
                        !menu.Items.OfType<ToolStripMenuItem>().Any(i => i.Text == "打开日志文件夹") &&
                        menu.Items.OfType<ToolStripMenuItem>().Last().Text == "最近打开的窗口…",
                        "recent windows menu is disabled until a window was recorded and sits at the bottom without a log-folder item");
                PumpTask(WorkspaceTask(form, "CreateTabAsync", new object?[] { null }));
                service.Paths[5] = new AppSettings().NewTabDirectory;
                Check(recentStore.Value.Entries.Count == 1 &&
                    recentStore.Value.Entries[0].Directory == new AppSettings().NewTabDirectory,
                    "creating a tab records its directory in the recent window history immediately");
                using (var menu = MakeMenu(form, "CreateSessionMenu"))
                    Check(MenuItem(menu, "最近打开的窗口…").Enabled && MenuItem(menu, "最近打开的窗口…").ToolTipText.Contains("100"),
                        "recent windows menu becomes available once history has an entry");
                service.Paths[6] = @"C:\One"; service.Paths[7] = @"D:\Two";
                var workspace = new SavedWorkspace
                {
                    Name = "最近打开的窗口",
                    Tabs = new List<WorkspaceTab>
                    {
                        new WorkspaceTab { Directory = @"C:\One", Alias = "第一" },
                        new WorkspaceTab { Directory = @"D:\Two" }
                    }
                };
                PumpTask(WorkspaceTask(form, "OpenWorkspaceAsync", workspace));
                Check(host.Sessions.Count == 3 && recentStore.Value.Entries.Count == 3 &&
                    recentStore.Value.Entries[0].Directory == @"D:\Two" &&
                    recentStore.Value.Entries.Any(e => e.Directory == @"C:\One" && e.Alias == "第一"),
                    "batch restoring selected recent windows records each restored directory in MRU order with aliases");
                recentStore.Fail = true;
                service.Paths[8] = new AppSettings().NewTabDirectory;
                int savesBeforeFail = recentStore.Saves;
                PumpTask(WorkspaceTask(form, "CreateTabAsync", new object?[] { null }));
                Check(recentStore.Saves == savesBeforeFail && host.Sessions.Count == 4 &&
                    UiField<RecentWindowHistory>(form, "recentWindows").Entries.Count == 3,
                    "a recent history write failure keeps the in-memory entry and does not break tab creation");
                recentStore.Fail = false;
                int saves = recentStore.Saves;
                PumpTask(WorkspaceTask(form, "SaveSessionAsync", true));
                Check(recentStore.Saves == saves, "unchanged tab directories do not rewrite the recent history file");
            }
            host.DetachAll();
        }
    }
}
