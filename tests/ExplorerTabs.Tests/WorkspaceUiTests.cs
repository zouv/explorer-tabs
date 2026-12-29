using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ExplorerTabs.Core;
namespace ExplorerTabs.Tests
{
    internal static partial class Program
    {
        private static readonly Type MainType = Assembly.Load("ExplorerTabs").GetType("ExplorerTabs.App.MainForm", true)!;
        private static Form WorkspaceForm(HostController host, WorkspaceService service, string directory, WorkspaceStore store, AppSettings? settings = null)
        {
            var form = (Form)Activator.CreateInstance(MainType, host, new AppLog(Path.Combine(directory, "ui.log")), settings ?? new AppSettings(), null, service)!;
            MakeHidden(form); MainType.GetMethod("ConfigureLibrary")!.Invoke(form, new object[] { store, store.Value }); return form;
        }
        private static Task WorkspaceTask(Form form, string method, params object?[] arguments)
        {
            // Hidden forms do not run Application.Run; DoEvents can uninstall its context between calls.
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            return (Task)UiCall(form, method, arguments)!;
        }
        private static void WorkspaceUiSmoke()
        {
            Console.WriteLine("Workspace UI smoke: hidden forms and fake windows/Shell only. No Show, hooks or user window operations.");
            var directory = Path.Combine(Path.GetTempPath(), "ExplorerTabs-workspace-ui-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
            var context = SynchronizationContext.Current; SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            try
            {
                WindowPreferenceUiTests(directory);
                var api = new FakeWindows(); var closer = new TestCloser(); var host = new HostController(api, new FakeStore(), closer); var service = new WorkspaceService(); var store = new WorkspaceStore();
                var one = Add(host, 1); var two = Add(host, 2); host.RenameTab(one, "资料 & 开发"); host.Activate(two, Bounds);
                using (var form = WorkspaceForm(host, service, directory, store))
                {
                    var openTabRead = WorkspaceTask(form, "ReadOpenTabDirectoriesAsync");
                    PumpTask(openTabRead);
                    var openTabList = ((System.Collections.IEnumerable)openTabRead.GetType().GetProperty("Result")!.GetValue(openTabRead)!).Cast<object>().ToArray();
                    Check(openTabList.Length == 2 && (string)openTabList[0].GetType().GetProperty("Directory")!.GetValue(openTabList[0])! == @"C:\Folder1",
                        "library manager collects the currently open tab directories");
                    PumpTask(WorkspaceTask(form, "SaveSessionAsync", false));
                    Check(store.Saves == 1 && store.Value.LastSession!.ActiveIndex == 1 && store.Value.LastSession.Tabs[0].Alias == "资料 & 开发" && store.Value.LastSession.Tabs[1].Directory == @"C:\Folder2", "hidden host saves current paths, order, alias and active index");
                    PumpTask(WorkspaceTask(form, "SaveSessionAsync", true)); Check(store.Saves == 1, "unchanged automatic session does not rewrite workspace file");
                    service.FailHandle = 2; PumpTask(WorkspaceTask(form, "SaveSessionAsync", true));
                    Check(store.Saves == 1 && store.Value.LastSession!.Tabs.Count == 2, "partial directory failure preserves complete previous session"); service.FailHandle = 0;
                    service.Paths[1] = @"D:\NewPath"; store.Fail = true; Throws(() => PumpTask(WorkspaceTask(form, "SaveSessionAsync", false)));
                    Check(UiField<WorkspaceLibrary>(form, "library").LastSession!.Tabs[0].Directory == @"C:\Folder1", "failed persistence leaves live workspace library unchanged"); store.Fail = false;
                    service.HoldRead = true; var stale = WorkspaceTask(form, "SaveSessionAsync", true); host.MoveTab(two, 0); service.FinishRead(); PumpTask(stale);
                    Check(store.Saves == 1, "tab order changed during async read rejects stale session instead of committing"); host.MoveTab(one, 0); service.HoldRead = false;
                    var beforeClose = closer.Calls.Count; service.HoldRead = true; var close = WorkspaceTask(form, "CloseTabAsync", one);
                    PumpTask(WorkspaceTask(form, "CloseTabAsync", one)); host.Activate(two, Bounds); service.FinishRead(); PumpTask(close);
                    Check(closer.Calls.Count == beforeClose + 1 && closer.Calls.Last() == 1 && host.Sessions.Count == 2 && !api.Events.Any(e => e.StartsWith("restore")), "rapid duplicate close is coalesced and stays anchored after active tab changes");
                    var before = host.Sessions.ToArray(); api.Alive.Remove(1); host.PruneLost(); UiCall(form, "CompleteClosedTabs", new object[] { before });
                    Check(UiField<Stack<WorkspaceTab>>(form, "closedTabs").Count == 1 && host.Sessions.Single() == two, "confirmed target disappearance populates reopen stack without detach");
                    service.HoldRead = false; service.NextHandle = 3; PumpTask(WorkspaceTask(form, "ReopenTabAsync"));
                    Check(host.Sessions.Count == 2 && host.Active!.Identity.Handle == 3 && host.Active.CustomTitle == "资料 & 开发" && service.CreatedPaths.Last() == @"D:\NewPath" && UiField<Stack<WorkspaceTab>>(form, "closedTabs").Count == 0, "reopen uses captured directory/alias and consumes only successful entry");
                    Check(service.Exclusions.Last().Contains(2), "workspace creation excludes already-managed HWND identities");
                }
                var autoApi = new FakeWindows(); autoApi.Alive.Add(5);
                var autoHost = new HostController(autoApi, new FakeStore(), new TestCloser()); var autoService = new WorkspaceService(); var autoStore = new WorkspaceStore();
                using (var form = WorkspaceForm(autoHost, autoService, directory, autoStore))
                {
                    UiCall(form, "AttachSelectedWindows", (IEnumerable<WindowIdentity>)new[] { Identity(5) });
                    Check(autoStore.Saves == 0, "workspace change leaves saving to the monitor instead of writing inline");
                    UiCall(form, "PollWindows");
                    Check(PumpUntil(() => autoStore.Saves == 1 && autoStore.Value.LastSession!.Tabs.Single().Directory == @"C:\Folder5", 1200),
                        "workspace change is auto-saved on the first monitor tick without the old initial 20-second wait");
                }
                var silentHost = new HostController(new FakeWindows(), new FakeStore()); Add(silentHost, 1);
                var silentService = new WorkspaceService { HoldRead = true };
                using (var form = WorkspaceForm(silentHost, silentService, directory, new WorkspaceStore()))
                {
                    var automatic = WorkspaceTask(form, "SaveSessionAsync", true);
                    Check(UiField<bool>(form, "workspaceOperationSilent") &&
                        !UiField<Button>(form, "cancelCreation").Visible,
                        "automatic session save is silent and never exposes the cancel glyph");
                    PumpFor(700);
                    Check(!UiField<Button>(form, "cancelCreation").Visible,
                        "silent automatic save stays hidden after the reveal delay");
                    UiCall(form, "PollWindows");
                    Check(!UiField<Button>(form, "cancelCreation").Visible,
                        "monitor polling does not re-show cancel for a silent autosave");
                    silentService.FinishRead(); PumpTask(automatic);
                    Check(!UiField<bool>(form, "workspaceOperationSilent") &&
                        !UiField<Button>(form, "cancelCreation").Visible,
                        "silent autosave clears its flag and keeps cancel hidden");

                    silentService.HoldRead = true;
                    var manual = WorkspaceTask(form, "SaveSessionAsync", false);
                    Check(!UiField<bool>(form, "workspaceOperationSilent"), "manual session save is not silent");
                    Check(PumpUntil(() => UiField<Button>(form, "cancelCreation").Visible, 1200),
                        "manual session save exposes the cancel glyph");
                    UiCall(form, "PollWindows");
                    Check(UiField<Button>(form, "cancelCreation").Visible,
                        "monitor polling keeps cancel visible for user-initiated workspace work");
                    silentService.FinishRead(); PumpTask(manual);
                    Check(!UiField<Button>(form, "cancelCreation").Visible,
                        "manual save hides cancel after completion");
                }
                var restoreApi = new FakeWindows(); var restoreHost = new HostController(restoreApi, new FakeStore()); var restoreService = new WorkspaceService(); var library = new WorkspaceStore { Value = new WorkspaceLibrary { LastSession = SampleWorkspace() } };
                using (var form = WorkspaceForm(restoreHost, restoreService, directory, library))
                {
                    Check(UiField<Control>(form, "sessionOffer").Visible && restoreHost.Sessions.Count == 0 && restoreService.Creates == 0, "startup offers saved session without auto-opening any Explorer");
                    var saved = SampleWorkspace(); saved.ActiveIndex = 0; PumpTask(WorkspaceTask(form, "OpenWorkspaceAsync", saved));
                    Check(restoreService.CreatedPaths.SequenceEqual(saved.Tabs.Select(t => t.Directory)) && restoreHost.Sessions.Select(s => s.CustomTitle).SequenceEqual(saved.Tabs.Select(t => t.Alias)), "explicit restore serializes creation order and preserves aliases");
                    Check(restoreHost.Active == restoreHost.Sessions[0] && !UiField<Control>(form, "sessionOffer").Visible, "restore selects saved active index only after completed creation");
                }
                StartupRecoveryOfferTests(directory);
                var cancelHost = new HostController(new FakeWindows(), new FakeStore()); var cancelService = new WorkspaceService { HoldCreate = true };
                using (var form = WorkspaceForm(cancelHost, cancelService, directory, new WorkspaceStore()))
                {
                    var pending = WorkspaceTask(form, "OpenWorkspaceAsync", SampleWorkspace()); UiField<CancellationTokenSource>(form, "workspaceOperation").Cancel(); cancelService.FinishCreate(); PumpTask(pending);
                    Check(cancelHost.Sessions.Count == 0 && cancelService.Creates == 1, "cancelled restore never attaches late success or starts remaining tabs");
                }
                RestoreRetryUiTests(directory);
                var keyApi = new FakeWindows(); for (int i = 5; i <= 10; i++) keyApi.Alive.Add(i);
                var keyHost = new HostController(keyApi, new FakeStore());
                for (int i = 1; i <= 10; i++) Add(keyHost, i);
                keyHost.Activate(keyHost.Sessions[0], Bounds);
                using (var form = WorkspaceForm(keyHost, new WorkspaceService(), directory, new WorkspaceStore()))
                {
                    keyHost.SetMark(keyHost.Sessions[2], 9);
                    keyHost.SetMark(keyHost.Sessions[5], 0);
                    PumpTask(WorkspaceTask(form, "ExecuteCommandAsync", HostCommand.Tab9));
                    Check(keyHost.Active == keyHost.Sessions[2], "Ctrl+9 selects the tab marked 9, not the ninth tab");
                    PumpTask(WorkspaceTask(form, "ExecuteCommandAsync", HostCommand.LastTab));
                    Check(keyHost.Active == keyHost.Sessions[5], "Ctrl+0 selects the tab marked 0, not the last tab");
                    var beforeUnmarked = keyHost.Active;
                    PumpTask(WorkspaceTask(form, "ExecuteCommandAsync", HostCommand.Tab1));
                    Check(keyHost.Active == beforeUnmarked, "an unmarked number shortcut does not fall back to a positional tab");
                }
                var disposedHost = new HostController(new FakeWindows(), new FakeStore()); var disposeService = new WorkspaceService { HoldCreate = true };
                var disposed = WorkspaceForm(disposedHost, disposeService, directory, new WorkspaceStore());
                var lateRestore = WorkspaceTask(disposed, "OpenWorkspaceAsync", SampleWorkspace()); disposed.Dispose(); disposeService.FinishCreate(); PumpTask(lateRestore);
                Check(disposedHost.Sessions.Count == 0 && disposeService.Creates == 1, "disposed host cannot attach late restore result or continue the batch");
                var disposeCloser = new TestCloser(); var closeHost = new HostController(new FakeWindows(), new FakeStore(), disposeCloser); var closeTarget = Add(closeHost, 1); var closeService = new WorkspaceService { HoldRead = true };
                var closingForm = WorkspaceForm(closeHost, closeService, directory, new WorkspaceStore());
                var lateClose = WorkspaceTask(closingForm, "CloseTabAsync", closeTarget); closingForm.Dispose(); closeService.FinishRead(); PumpTask(lateClose);
                Check(disposeCloser.Calls.Count == 0 && closeHost.Sessions.Count == 1, "dispose cancels directory capture and never sends late close");
                ResponsivenessUiTests(directory);
                MenuLifetimeTests(directory);
                MenuConsistencyTests(directory);
                RecentWindowsUiTests(directory);
                LayoutAndDialogTests(directory);
                HoverCloseTest(directory);
                CloseFocusTests(directory);
                ExitBehaviorTests(directory);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(context);
                foreach (var own in Directory.GetFiles(directory)) File.Delete(own); Directory.Delete(directory);
            }
        }
        private static void RestoreRetryUiTests(string directory)
        {
            var retryHost = new HostController(new FakeWindows(), new FakeStore()); var retryService = new WorkspaceService();
            retryService.CreateFailures.Enqueue(new COMException("未指定的错误", unchecked((int)0x80004005)));
            retryService.CreateFailures.Enqueue(new InvalidOperationException("Shell 未返回窗口"));
            var saved = SampleWorkspace();
            using (var form = WorkspaceForm(retryHost, retryService, directory, new WorkspaceStore()))
            {
                MainType.GetProperty("RestoreRetryDelay", PrivateInstance)!.SetValue(form, new Func<int, TimeSpan>(_ => TimeSpan.FromMilliseconds(10)));
                var pending = WorkspaceTask(form, "OpenWorkspaceAsync", saved);
                var pendingView = UiField<Control>(form, "pendingView");
                Check(pendingView.Visible && UiField<string>(pendingView, "title").Contains("恢复"),
                    "restore immediately shows the content waiting surface instead of staying silent");
                Check(PumpUntil(() => retryService.Creates >= 3, 2000),
                    "transient Shell activation failures are retried without user action");
                PumpTask(pending);
                Check(retryHost.Sessions.Count == saved.Tabs.Count && retryService.Creates == saved.Tabs.Count + 2,
                    "retry resumes the batch and restores every saved tab");
                Check(!pendingView.Visible,
                    "successful restore closes the waiting surface and shows the restored tabs");
            }
            var stopHost = new HostController(new FakeWindows(), new FakeStore()); var stopService = new WorkspaceService();
            stopService.CreateFailures.Enqueue(new COMException("未指定的错误", unchecked((int)0x80004005)));
            using (var form = WorkspaceForm(stopHost, stopService, directory, new WorkspaceStore()))
            {
                MainType.GetProperty("RestoreRetryDelay", PrivateInstance)!.SetValue(form, new Func<int, TimeSpan>(_ => TimeSpan.FromSeconds(30)));
                var pending = WorkspaceTask(form, "OpenWorkspaceAsync", SampleWorkspace());
                var pendingView = UiField<Control>(form, "pendingView");
                Check(PumpUntil(() => UiField<string>(pendingView, "hint").Contains("尚未就绪"), 1000),
                    "content waiting surface shows the Shell failure reason and the retry");
                var stopButton = UiField<Button>(pendingView, "actionButton");
                Check(stopButton.Visible, "stop control is offered on the content waiting surface");
                stopButton.PerformClick();
                PumpTask(pending);
                Check(stopHost.Sessions.Count == 0 && stopService.Creates == 1,
                    "stopping the wait cancels further retries and keeps the batch stopped");
                Check(pendingView.Visible && UiField<string>(pendingView, "title").Contains("已停止"),
                    "stopped restore keeps a content result explaining remaining tabs can be opened manually");
                UiField<Button>(pendingView, "actionButton").PerformClick();
                Check(!pendingView.Visible, "closing the stopped result returns to the empty content area");
            }
            var permanentHost = new HostController(new FakeWindows(), new FakeStore()); var permanentService = new WorkspaceService();
            permanentService.CreateFailures.Enqueue(new ExplorerDirectoryUnavailableException(@"C:\Gone"));
            using (var form = WorkspaceForm(permanentHost, permanentService, directory, new WorkspaceStore()))
            {
                MainType.GetProperty("RestoreRetryDelay", PrivateInstance)!.SetValue(form, new Func<int, TimeSpan>(_ => TimeSpan.FromMilliseconds(10)));
                PumpTask(WorkspaceTask(form, "OpenWorkspaceAsync", SampleWorkspace()));
                Check(permanentService.Creates == 2 && permanentHost.Sessions.Count == 1,
                    "missing directory is reported once and the batch continues without infinite retry");
                var pendingView = UiField<Control>(form, "pendingView");
                Check(pendingView.Visible && UiField<string>(pendingView, "title").Contains("未打开") &&
                    UiField<string>(pendingView, "hint").Contains("文件夹不存在"),
                    "permanent failure reason stays visible on the content result surface");
            }
        }
        private static void StartupRecoveryOfferTests(string directory)
        {
            var saved = SampleWorkspace(); var store = new WorkspaceStore { Value = new WorkspaceLibrary { LastSession = saved } };
            var host = new HostController(new FakeWindows(), new FakeStore()); var service = new WorkspaceService();
            using (var form = WorkspaceForm(host, service, directory, store))
            {
                MainType.GetMethod("ConfigureStartupRecovery")!.Invoke(form, new object[] { 9 });
                UiCall(form, "ShowSessionOffer");
                var offer = UiField<Control>(form, "sessionOffer");
                var text = UiField<Label>(form, "sessionOfferText");
                var restore = UiField<Button>(form, "sessionOfferRestore");
                Check(offer.Visible && text.Text.Contains("9 个原窗口") && text.Text.Contains(saved.Tabs.Count + " 个窗口目录") && service.Creates == 0,
                    "all-missing startup distinguishes lost windows from saved directories without creating Explorer");
                MainType.GetMethod("ConfigureLibrary")!.Invoke(form, new object?[] { null, store.Value });
                Check(restore.Enabled, "read-only readable session still permits explicit reopening");
                restore.PerformClick();
                UiField<WorkspaceLibrary>(form, "library").LastSession!.Tabs[0].Directory = @"C:\ChangedAfterClick";
                Check(PumpUntil(() => host.Sessions.Count == saved.Tabs.Count && UiField<CancellationTokenSource?>(form, "workspaceOperation") == null, 3000),
                    "startup invitation opens only after its explicit queued click");
                Check(service.CreatedPaths.SequenceEqual(saved.Tabs.Select(t => t.Directory)) && !offer.Visible && store.Saves == 0,
                    "startup click uses a deep-copied snapshot and leaves prior library untouched");
            }
            var dismissedStore = new WorkspaceStore { Value = new WorkspaceLibrary { LastSession = SampleWorkspace() } };
            using (var form = WorkspaceForm(new HostController(new FakeWindows(), new FakeStore()), new WorkspaceService(), directory, dismissedStore))
            {
                MainType.GetMethod("ConfigureStartupRecovery")!.Invoke(form, new object[] { 9 }); UiCall(form, "ShowSessionOffer");
                UiField<Button>(form, "sessionOfferDismiss").PerformClick(); UiCall(form, "ShowSessionOffer");
                Check(!UiField<Control>(form, "sessionOffer").Visible && dismissedStore.Saves == 0 && dismissedStore.Value.LastSession != null,
                    "dismissal survives invitation refresh and never deletes or overwrites saved session");
            }
            foreach (bool hasSnapshot in new[] { false, true })
            using (var form = WorkspaceForm(new HostController(new FakeWindows(), new FakeStore()), new WorkspaceService(), directory,
                new WorkspaceStore { Value = new WorkspaceLibrary { LastSession = hasSnapshot ? SampleWorkspace() : null } }, new AppSettings { RememberSession = false }))
            {
                Check(!UiField<Control>(form, "sessionOffer").Visible, "remember-session disabled preserves ordinary startup behavior");
                MainType.GetMethod("ConfigureStartupRecovery")!.Invoke(form, new object[] { 9 }); UiCall(form, "ShowSessionOffer");
                Check(UiField<Control>(form, "sessionOffer").Visible && !UiField<Button>(form, "sessionOfferRestore").Visible &&
                    UiField<Label>(form, "sessionOfferText").Text.Contains(hasSnapshot ? "窗口记录与恢复" : "没有可用"),
                    "missing-window notice handles absent snapshots and disabled preference without a misleading reopen button");
            }
            using (var form = WorkspaceForm(new HostController(new FakeWindows(), new FakeStore()), new WorkspaceService(), directory,
                new WorkspaceStore { Value = new WorkspaceLibrary { LastSession = SampleWorkspace() } }))
            {
                MainType.GetMethod("ConfigureStartupRecovery")!.Invoke(form, new object[] { 9 }); UiCall(form, "ShowSessionOffer");
                UiCall(form, "ClearSavedSession");
                Check(!UiField<Control>(form, "sessionOffer").Visible && UiField<SavedWorkspace?>(form, "offeredSession") == null,
                    "clearing saved session hides invitation and drops its deleted snapshot");
                UiCall(form, "ShowSessionOffer");
                Check(!UiField<Button>(form, "sessionOfferRestore").Visible && UiField<Label>(form, "sessionOfferText").Text.Contains("没有可用"),
                    "missing-window invitation refresh cannot reopen a deleted snapshot");
            }
            foreach (float scale in new[] { 1f, 1.25f, 1.5f })
            using (var form = WorkspaceForm(new HostController(new FakeWindows(), new FakeStore()), new WorkspaceService(), directory,
                new WorkspaceStore { Value = new WorkspaceLibrary { LastSession = SampleWorkspace() } }))
            {
                MainType.GetMethod("ConfigureStartupRecovery")!.Invoke(form, new object[] { 100 }); UiCall(form, "ShowSessionOffer");
                form.Scale(new SizeF(scale, scale)); form.ClientSize = new Size((int)(736 * scale), (int)(516 * scale)); form.PerformLayout();
                var offer = UiField<Control>(form, "sessionOffer"); UiCall(form, "LayoutSessionOffer"); offer.PerformLayout(); form.PerformLayout();
                var visible = offer.Controls.Cast<Control>().Where(c => c.Visible).ToArray();
                Check(visible.All(c => c.Left >= 0 && c.Right <= offer.ClientSize.Width && c.Bottom <= offer.ClientSize.Height),
                    "startup invitation text and buttons fit minimum width at scale " + scale);
                int center = visible[0].Top + visible[0].Height / 2;
                Check(visible.All(c => Math.Abs(c.Top + c.Height / 2 - center) <= 1) && offer.Height <= (int)(42 * scale),
                    "startup invitation stays on one compact row at scale " + scale);
            }
        }
        private static void MenuLifetimeTests(string directory)
        {
            using (var form = WorkspaceForm(new HostController(new FakeWindows(), new FakeStore()), new WorkspaceService(), directory, new WorkspaceStore()))
            {
                var reasons = new[] { ToolStripDropDownCloseReason.AppClicked, ToolStripDropDownCloseReason.AppFocusChange, ToolStripDropDownCloseReason.Keyboard, ToolStripDropDownCloseReason.ItemClicked, ToolStripDropDownCloseReason.CloseCalled };
                foreach (var reason in reasons)
                using (var menu = new MenuLifecycleProbe())
                {
                    var parent = new ToolStripMenuItem("Nested menu"); parent.DropDownItems.Add("Child"); menu.Items.Add(parent);
                    var child = parent.DropDown; int disposalCount = 0; menu.Disposed += (_, __) => disposalCount++;
                    UiCall(form, "ShowManagedMenu", menu, UiField<Button>(form, "newTab"));
                    Check(UiField<int>(form, "modalDepth") == 1, "menu opening blocks shortcuts without showing an interactive popup: " + reason);
                    var dismissMonitor = UiField<object>(form, "menuDismiss");
                    Check(!(bool)dismissMonitor.GetType().GetProperty("IsActive")!.GetValue(dismissMonitor)!,
                        "hidden lifecycle probe never installs the global menu-dismiss hook: " + reason);
                    menu.FinishClose(reason); menu.FinishClose(reason);
                    Check(!menu.IsDisposed && !child.IsDisposed && UiField<int>(form, "modalDepth") == 1, "Closed keeps root/submenu and scope alive until close returns: " + reason);
                    Application.DoEvents();
                    Check(menu.IsDisposed && child.IsDisposed && disposalCount == 1 && UiField<int>(form, "modalDepth") == 0, "next UI turn disposes menu tree exactly once and releases scope: " + reason);
                }
                Check(UiField<Dictionary<ContextMenuStrip, Action>>(form, "managedMenuCleanups").Count == 0 && UiField<HashSet<ContextMenuStrip>>(form, "closedManagedMenus").Count == 0, "repeated menu open/close leaves no owned menu or queued cleanup leak");
                using (var screenMenu = new MenuLifecycleProbe())
                {
                    UiCall(form, "ShowManagedMenuAtScreenPoint", screenMenu, new Point(200, 200));
                    Check(UiField<int>(form, "modalDepth") == 1, "screen-point app menu opens with modal scope");
                    screenMenu.FinishClose(ToolStripDropDownCloseReason.AppClicked);
                    Application.DoEvents();
                    Check(screenMenu.IsDisposed && UiField<int>(form, "modalDepth") == 0, "screen-point app menu disposes after the next UI turn");
                }
                using (var cancelled = new MenuLifecycleProbe())
                {
                    cancelled.Opening += (_, e) => e.Cancel = true;
                    UiCall(form, "ShowManagedMenu", cancelled, UiField<Button>(form, "newTab"));
                    Check(UiField<int>(form, "modalDepth") == 0 && !cancelled.IsDisposed, "cancelled opening before scope never enables modal interaction");
                    Application.DoEvents(); Check(cancelled.IsDisposed, "cancelled Opening without Closed still disposes temporary menu");
                }
                using (var cancelledLate = new MenuLifecycleProbe { CancelAfterOpening = true })
                {
                    UiCall(form, "ShowManagedMenu", cancelledLate, UiField<Button>(form, "newTab"));
                    Check(UiField<int>(form, "modalDepth") == 1, "late Opening cancellation retains scope until show returns");
                    Application.DoEvents(); Check(cancelledLate.IsDisposed && UiField<int>(form, "modalDepth") == 0, "late cancellation releases scope without relying on Closed");
                }
                using (var failed = new MenuLifecycleProbe { ThrowAfterOpening = true })
                {
                    Throws(() => UiCall(form, "ShowManagedMenu", failed, UiField<Button>(form, "newTab")));
                    Application.DoEvents(); Check(failed.IsDisposed && UiField<int>(form, "modalDepth") == 0, "failed menu show releases registered ownership and modal scope");
                }
                using (var clicked = new MenuLifecycleProbe())
                {
                    bool ran = false, cleanupBeforeAction = false;
                    clicked.Items.Add("Queued action", null, (_, __) => UiCall(form, "QueueMenuAction", (Action)(() => { ran = true; cleanupBeforeAction = clicked.IsDisposed && UiField<int>(form, "modalDepth") == 0; })));
                    UiCall(form, "RegisterManagedMenu", clicked); clicked.RaiseOpening();
                    clicked.Items[0].PerformClick(); clicked.FinishClose(ToolStripDropDownCloseReason.ItemClicked);
                    Check(!ran && !clicked.IsDisposed, "Item.Click cannot execute queued action or dispose menu inside framework close stack");
                    Application.DoEvents(); Check(ran && cleanupBeforeAction, "click posted before Closed still drains closed menus before running command");
                }
                var log = File.ReadAllText(Path.Combine(directory, "ui.log"));
                Check(log.Contains("Menu opened:") && log.Contains("Menu close queued:") && log.Contains("Menu disposed:") && log.Contains("Menu show failed:"), "menu lifecycle and show failure emit diagnostics without swallowing the failure");
            }
            var groupedApi = new FakeWindows(); var groupedHost = new HostController(groupedApi, new FakeStore()); Add(groupedHost, 1, HostingMode.Grouped);
            using (var form = WorkspaceForm(groupedHost, new WorkspaceService(), directory, new WorkspaceStore(), new AppSettings { Mode = HostingMode.Grouped }))
            using (var menu = new MenuLifecycleProbe())
            {
                UiCall(form, "RegisterManagedMenu", menu); menu.RaiseOpening();
                Check(!groupedApi.Visible.Contains(1), "grouped Explorer is hidden while menu is open");
                menu.FinishClose(ToolStripDropDownCloseReason.AppClicked);
                Check(!groupedApi.Visible.Contains(1), "Closed does not re-show grouped Explorer inside framework dropdown close stack");
                Application.DoEvents(); Check(groupedApi.Visible.Contains(1) && menu.IsDisposed, "next UI turn restores grouped Explorer after dropdown close completes");
            }
            {
                var form = WorkspaceForm(new HostController(new FakeWindows(), new FakeStore()), new WorkspaceService(), directory, new WorkspaceStore()); var menu = new MenuLifecycleProbe();
                UiCall(form, "RegisterManagedMenu", menu); menu.RaiseOpening();
                UiAnyCall(form, "DestroyHandle"); menu.FinishClose(ToolStripDropDownCloseReason.CloseCalled);
                Check(!menu.IsDisposed && !form.IsHandleCreated, "lost host handle never forces synchronous disposal from Closed");
                form.Dispose(); Check(menu.IsDisposed && UiField<int>(form, "modalDepth") == 0, "host Dispose owns cleanup when no UI handle can accept a callback");
            }
            foreach (bool closeFirst in new[] { false, true })
            {
                var api = new FakeWindows(); var host = new HostController(api, new FakeStore()); Add(host, 1);
                var form = WorkspaceForm(host, new WorkspaceService(), directory, new WorkspaceStore()); var menu = new MenuLifecycleProbe();
                bool ran = false; UiCall(form, "RegisterManagedMenu", menu); menu.RaiseOpening();
                UiCall(form, "QueueMenuAction", (Action)(() => ran = true));
                if (closeFirst) menu.FinishClose(ToolStripDropDownCloseReason.CloseCalled);
                int beforeDispose = api.Events.Count; form.Dispose(); Application.DoEvents();
                Check(menu.IsDisposed && UiField<int>(form, "modalDepth") == 0 && UiField<Dictionary<ContextMenuStrip, Action>>(form, "managedMenuCleanups").Count == 0, "host Dispose cleans open/pending menus even if posted callback never runs: " + closeFirst);
                Check(!ran && api.Events.Count == beforeDispose, "Dispose skips pending menu commands and never re-shows fake Explorer: " + closeFirst);
            }
            foreach (var command in new[] { "恢复默认名称", "分离此标签" })
            {
                var host = new HostController(new FakeWindows(), new FakeStore()); var first = Add(host, 1); Add(host, 2); host.RenameTab(first, "Alias");
                using (var form = WorkspaceForm(host, new WorkspaceService(), directory, new WorkspaceStore()))
                {
                    UiCall(form, "RefreshTabs"); var strip = UiField<FlowLayoutPanel>(form, "tabs"); var menu = strip.Controls[0].ContextMenuStrip!;
                    UiAnyCall(menu, "OnOpening", new System.ComponentModel.CancelEventArgs());
                    menu.Items.Cast<ToolStripItem>().First(item => item.Text == command).PerformClick();
                    Check(!menu.IsDisposed && host.Sessions[0] == first && first.CustomTitle == "Alias", "tab menu command defers render/detach until native click stack returns: " + command);
                    UiAnyCall(menu, "OnClosed", new ToolStripDropDownClosedEventArgs(ToolStripDropDownCloseReason.ItemClicked));
                    Check(menu.Handle != IntPtr.Zero && !menu.IsDisposed, "tab menu handle survives Closed before queued mutation: " + command);
                    Application.DoEvents();
                    bool result = command == "恢复默认名称" ? first.CustomTitle == null : !host.Sessions.Contains(first);
                    Check(result && menu.IsDisposed == (command == "分离此标签") && UiField<int>(form, "modalDepth") == 0, "queued tab mutation reuses surviving menu and disposes removed tab menu: " + command);
                }
            }
        }
        // Exercise real ContextMenuStrip events/handles, but never show a native popup or run a host.
        private sealed class MenuLifecycleProbe : ContextMenuStrip
        {
            public bool CancelAfterOpening, ThrowAfterOpening;
            public void RaiseOpening() => OnOpening(new System.ComponentModel.CancelEventArgs());
            protected override void SetVisibleCore(bool visible)
            {
                if (!visible) return;
                var args = new System.ComponentModel.CancelEventArgs(); OnOpening(args);
                if (ThrowAfterOpening) throw new InvalidOperationException("Fake menu Show failure");
                if (CancelAfterOpening) args.Cancel = true;
                if (!args.Cancel) OnOpened(EventArgs.Empty);
            }
            public void FinishClose(ToolStripDropDownCloseReason reason)
            {
                OnClosed(new ToolStripDropDownClosedEventArgs(reason));
                // WinForms still accesses the dropdown handle after Closed (the user's crashing stack).
                var handle = Handle;
                Check(handle != IntPtr.Zero, "framework can access dropdown handle after Closed");
            }
        }
        private static object? UiAnyCall(object target, string method, params object?[] arguments) =>
            target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(target, arguments);
        private static void HoverCloseTest(string directory)
        {
            var api = new FakeWindows(); var closer = new TestCloser(); var host = new HostController(api, new FakeStore(), closer);
            var one = Add(host, 1); host.Activate(one, Bounds);
            using (var form = WorkspaceForm(host, new WorkspaceService(), directory, new WorkspaceStore()))
            {
                form.Width = 720; UiCall(form, "RefreshTabs"); form.PerformLayout();
                var tabs = UiField<FlowLayoutPanel>(form, "tabs");
                var button = TabControls(tabs).Single();
                var buttonType = button.GetType();
                buttonType.GetMethod("OnMouseEnter", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, new object[] { EventArgs.Empty });
                var point = new Point(button.Width - 10, button.Height / 2);
                var mouse = new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0);
                buttonType.GetMethod("OnMouseDown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, new object[] { mouse });
                buttonType.GetMethod("OnMouseUp", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, new object[] { mouse });
                for (int i = 0; i < 40 && closer.Calls.Count == 0; i++) { Application.DoEvents(); Thread.Sleep(10); }
                Check(closer.Calls.Count == 1 && closer.Calls[0] == 1, "hover close button queues a precise Explorer close");
            }
            host.DetachAll();
        }

        private static void CloseFocusTests(string directory)
        {
            var api = new FakeWindows(); var host = new HostController(api, new FakeStore());
            var one = Add(host, 1); var two = Add(host, 2); var three = Add(host, 3);
            host.Activate(two, Bounds);
            using (var form = WorkspaceForm(host, new WorkspaceService(), directory, new WorkspaceStore()))
            {
                api.Alive.Remove(2); UiCall(form, "PollWindows");
                Check(host.Active == one, "closing the active middle tab focuses its left neighbour");
                host.Activate(one, Bounds); api.Alive.Remove(1); UiCall(form, "PollWindows");
                Check(host.Active == three, "closing the leftmost active tab falls back to the right neighbour");
                api.Alive.Add(4); Add(host, 4); host.Activate(three, Bounds); api.Alive.Remove(4); UiCall(form, "PollWindows");
                Check(host.Active == three, "closing a background tab keeps the active tab");
            }
            host.DetachAll();
        }

        private static void ExitBehaviorTests(string directory)
        {
            var api = new FakeWindows(); var closer = new TestCloser(); var host = new HostController(api, new FakeStore(), closer);
            Add(host, 1); Add(host, 2);
            using (var form = WorkspaceForm(host, new WorkspaceService(), directory, new WorkspaceStore()))
            {
                form.Close();
                Check(!form.IsDisposed && closer.Calls.Count == 2 && closer.Calls.Contains(1) && closer.Calls.Contains(2) &&
                    !api.Events.Any(e => e.StartsWith("restore")),
                    "user close requests every session window instead of restoring them");
                api.Alive.Remove(1); api.Alive.Remove(2);
                UiCall(form, "PollWindows"); Application.DoEvents();
                Check(form.IsDisposed && host.Sessions.Count == 0, "host exits after every session window has closed");
            }
            var restoreApi = new FakeWindows(); var restoreHost = new HostController(restoreApi, new FakeStore());
            Add(restoreHost, 1); Add(restoreHost, 2);
            var restoreStore = new WorkspaceStore { Value = new WorkspaceLibrary { LastSession = SampleWorkspace() } };
            using (var form = WorkspaceForm(restoreHost, new WorkspaceService(), directory, restoreStore))
            {
                UiCall(form, "CloseRestoringWindows"); Application.DoEvents();
                Check(form.IsDisposed && restoreApi.Events.Contains("restore:1") && restoreApi.Events.Contains("restore:2"),
                    "explicit restore-and-exit path detaches windows instead of closing them");
                Check(restoreStore.Saves == 1 && restoreStore.Value.LastSession == null,
                    "restore-and-exit clears the saved session so the next launch does not offer duplicate tabs");
            }
        }

        private static void LayoutAndDialogTests(string directory)
        {
            var api = new FakeWindows(); var host = new HostController(api, new FakeStore());
            for (int i = 1; i <= 100; i++) { api.Alive.Add(i); Add(host, i); } host.Activate(host.Sessions[0], Bounds);
            using (var form = WorkspaceForm(host, new WorkspaceService(), directory, new WorkspaceStore(), new AppSettings { WrapTabs = true, MaximumTabRows = 3 }))
            {
                form.Width = 720; UiCall(form, "RefreshTabs"); form.PerformLayout(); var tabs = UiField<FlowLayoutPanel>(form, "tabs"); tabs.PerformLayout();
                var controls = TabControls(tabs);
                Check(tabs.WrapContents && tabs.Height <= tabs.Padding.Vertical + 3 * 38 && controls.Select(c => c.Top).Distinct().Count() > 3, "100 wrapped tabs cap visible rows while retaining all rows");
                Check((bool)UiAnyCall(tabs, "HasVerticalScrollbar")! && !(bool)UiAnyCall(tabs, "HasHorizontalScrollbar")!,
                    "wrapped overflow uses the custom vertical bar only");
                Check(controls.All(c => c.Left >= 0 && c.Right <= tabs.ClientSize.Width), "all wrapped buttons fit client width including scrollbar");
                var trailingTab = UiField<Button>(form, "newTab");
                Check(trailingTab.Top == controls.Last().Top && trailingTab.Left >= controls.Last().Right,
                    "new-tab action stays on the last tab's row instead of wrapping alone");
                UiAnyCall(tabs, "Reveal", host.Sessions.Last()); Check(controls.Last().Bottom <= tabs.ClientSize.Height && ((Point)UiAnyCall(tabs, "ScrollPosition")!).Y > 0, "last wrapped tab reveals within capped viewport");
                int offset = ((Point)UiAnyCall(tabs, "ScrollPosition")!).Y; UiCall(form, "RefreshTabs"); Check(((Point)UiAnyCall(tabs, "ScrollPosition")!).Y == offset, "wrapped metadata redraw preserves vertical viewport");
                UiAnyCall(tabs, "ResetScrollPosition"); tabs.PerformLayout(); controls = TabControls(tabs); var source = controls[0]; var target = controls[5];
                UiCall(tabs, "BeginPointer", source, MouseButtons.Left, new Point(source.Left + 10, source.Top + 10)); UiCall(tabs, "MovePointer", source, new Point(target.Right - 2, target.Top + 15));
                var move = UiCall(tabs, "EndPointer", source, MouseButtons.Left, new Point(target.Right - 2, target.Top + 15))!;
                Check((int)move.GetType().GetProperty("Index")!.GetValue(move)! == 5 && host.Sessions[0].Identity.Handle == 1, "cross-row drag computes visual insertion without native mutations before drop dispatch");
                UiCall(tabs, "PublishMove", move); Check(host.Sessions[5].Identity.Handle == 1, "cross-row drop reaches host reorder");
                form.Width = 1100; form.PerformLayout(); tabs.PerformLayout(); Check(tabs.Height <= tabs.Padding.Vertical + 3 * 38 && !(bool)UiAnyCall(tabs, "HasHorizontalScrollbar")!, "width change recalculates multirow layout without horizontal overflow");
                UiAnyCall(tabs, "ConfigureLayout", false, 3); tabs.PerformLayout(); Check(!tabs.WrapContents && TabControls(tabs).All(c => c.Width >= 110 && c.Width <= 280) && (bool)UiAnyCall(tabs, "HasHorizontalScrollbar")!, "disabling wrap retains adaptive widths and horizontal overflow");
                Check(!api.Events.Any(e => e.StartsWith("restore")), "multirow layout and reorder never detach Explorer");
            }
            var menuHost = new HostController(new FakeWindows(), new FakeStore()); Add(menuHost, 1);
            using (var form = WorkspaceForm(menuHost, new WorkspaceService(), directory, new WorkspaceStore()))
            {
                using (var menu = (ContextMenuStrip)UiCall(form, "CreateDetachMenu")!)
                    Check(menu.Items.OfType<ToolStripMenuItem>().Select(i => i.Text).SequenceEqual(
                        new[] { "分离当前标签", "分离所有标签", "退出并保留窗口" }),
                        "detach menu contains only detach actions and retain-window exit");
                using (var menu = (ContextMenuStrip)UiCall(form, "CreateLibraryMenu")!)
                {
                    var items = menu.Items.OfType<ToolStripMenuItem>().Select(i => i.Text).ToArray();
                    Check(items.Take(3).SequenceEqual(new[] { "收藏当前窗口目录…", "收藏其他窗口目录…", "保存当前标签组…" }),
                        "favorites menu renames its save commands");
                    Check(items.Last() == "管理收藏与标签组…" && menu.Items[menu.Items.Count - 2] is ToolStripSeparator,
                        "favorites management entry stays at the bottom in its own group");
                }
                var markOne = menuHost.Sessions[0]; var markTwo = Add(menuHost, 2);
                menuHost.Activate(markOne, Bounds); UiCall(form, "RefreshTabs");
                using (var menu = (ContextMenuStrip)UiCall(form, "CreateTabMenu", markOne)!)
                {
                    var mark = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text.StartsWith("标记快捷键"));
                    var digits = mark.DropDownItems.OfType<ToolStripMenuItem>()
                        .Where(i => i.Text != "移除标记").Select(i => i.Text.Substring(0, 1)).ToArray();
                    Check(mark.Enabled && digits.SequenceEqual(new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" }),
                        "tab menu exposes a mark submenu for every Alt digit");
                    Check(!mark.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "移除标记").Enabled,
                        "remove-mark starts disabled for an unmarked tab");
                    mark.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text.StartsWith("2")).PerformClick();
                }
                Check(PumpUntil(() => markOne.MarkSlot == 2, 1000), "tab menu marks the selected digit");
                using (var menu = (ContextMenuStrip)UiCall(form, "CreateTabMenu", markOne)!)
                {
                    var mark = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text.StartsWith("标记快捷键"));
                    var current = mark.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text.StartsWith("2"));
                    Check(current.Checked && current.Text.Contains("当前") && mark.Text.Contains("Ctrl+2") &&
                        mark.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "移除标记").Enabled,
                        "marked digit shows checked/current state and enables removal");
                    Check((bool)UiCall(form, "SelectMarkedTab", 2)! && menuHost.Active == markOne,
                        "Ctrl+digit lookup selects the marked tab");
                }
                menuHost.SetMark(markTwo, 4); UiCall(form, "RefreshTabs");
                using (var menu = (ContextMenuStrip)UiCall(form, "CreateTabMenu", markOne)!)
                {
                    var other = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text.StartsWith("标记快捷键"))
                        .DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text.StartsWith("4"));
                    Check(!other.Checked && other.Text.Contains("其他标签") && other.ToolTipText.Contains(markTwo.DisplayTitle),
                        "the mark submenu shows digits used by other tabs, not only the current tab");
                }
                using (var menu = (ContextMenuStrip)UiCall(form, "CreateTabMenu", markTwo)!)
                    menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text.StartsWith("标记快捷键"))
                        .DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text.StartsWith("2")).PerformClick();
                Check(PumpUntil(() => markTwo.MarkSlot == 2 && markOne.MarkSlot == -1, 1000),
                    "reusing a digit moves the mark to the new tab");
                using (var menu = (ContextMenuStrip)UiCall(form, "CreateTabMenu", markTwo)!)
                    menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text.StartsWith("标记快捷键"))
                        .DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "移除标记").PerformClick();
                Check(PumpUntil(() => markTwo.MarkSlot == -1, 1000), "tab menu removes the selected mark");
            }
            menuHost.DetachAll();
            var settingsType = Assembly.Load("ExplorerTabs").GetType("ExplorerTabs.App.SettingsDialog", true)!;
            using (var dialog = (Form)Activator.CreateInstance(settingsType, new AppSettings(), false, true)!)
            {
                MakeHidden(dialog); Check(!dialog.ShowIcon && HasWindowRegion(dialog), "settings dialog removes the inherited title-bar icon and applies a small rounded region");
                Check(dialog.Padding.All == 1, "settings dialog reserves the shared 1px border ring");
                using (var bitmap = new Bitmap(dialog.Width, dialog.Height))
                {
                    dialog.DrawToBitmap(bitmap, dialog.ClientRectangle);
                    int midX = bitmap.Width / 2, midY = bitmap.Height / 2;
                    int border = Color.FromArgb(196, 208, 226).ToArgb(), white = Color.White.ToArgb();
                    int sidebar = Color.FromArgb(247, 249, 252).ToArgb();
                    Check(bitmap.GetPixel(0, midY).ToArgb() == border && bitmap.GetPixel(1, midY).ToArgb() == sidebar &&
                        bitmap.GetPixel(bitmap.Width - 1, midY).ToArgb() == border && bitmap.GetPixel(bitmap.Width - 2, midY).ToArgb() == white &&
                        bitmap.GetPixel(midX, 0).ToArgb() == border && bitmap.GetPixel(midX, 1).ToArgb() == white &&
                        bitmap.GetPixel(midX, bitmap.Height - 1).ToArgb() == border && bitmap.GetPixel(midX, bitmap.Height - 2).ToArgb() == white,
                        "settings dialog paints the shared border colour on every edge with a uniform 1px thickness");
                }
                var titleBar = dialog.Controls.Cast<Control>().Single(c => c.GetType().Name == "DialogTitleBar");
                var content = dialog.Controls.Cast<Control>().Single(c => c != titleBar);
                Check(dialog.Controls.Count == 2 && dialog.BackColor.ToArgb() == Color.FromArgb(196, 208, 226).ToArgb(),
                    "dialog background itself forms the solid 1px border ring");
                Check(titleBar.Region != null && !titleBar.Region.IsVisible(new PointF(1, 1)) &&
                    content.Region != null && !content.Region.IsVisible(new PointF(1, content.Height - 1)),
                    "rounded corners clip the square title bar and content so the border ring stays visible");
                Check(!UiField<CheckBox>(dialog, "wrap").Checked && !UiField<NumericUpDown>(dialog, "maximumRows").Enabled, "settings expose wrap off by default with row limit disabled");
                Check(!UiField<CheckBox>(dialog, "hideToTrayOnGlobalHotkey").Checked, "global hotkey tray option defaults to unchecked");
                var settingsDirectory = UiField<TextBox>(dialog, "directory");
                UiField<Button>(dialog, "thisPcPreset").PerformClick();
                Check(settingsDirectory.Text == "此电脑", "This PC preset selects the virtual target");
                UiField<Button>(dialog, "userPreset").PerformClick();
                Check(settingsDirectory.Text == Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "user-directory preset selects the profile folder");
                UiField<CheckBox>(dialog, "wrap").Checked = true; UiField<NumericUpDown>(dialog, "maximumRows").Value = 5;
                var grid = UiField<DataGridView>(dialog, "bindings"); grid.Rows[1].Cells[1].Value = grid.Rows[0].Cells[1].Value; ((Button)dialog.AcceptButton!).PerformClick();
                Check(dialog.DialogResult == DialogResult.None && UiField<Label>(dialog, "error").Text.Length > 0, "duplicate binding shows inline validation and keeps settings open");
                grid.Rows[1].Cells[1].Value = "";
                UiField<TextBox>(dialog, "globalHotkey").Text = "Ctrl+T"; ((Button)dialog.AcceptButton!).PerformClick();
                Check(dialog.DialogResult == DialogResult.None && UiField<Label>(dialog, "error").Text.Contains("全局快捷键"),
                    "global hotkey conflicting with a host shortcut stays inline");
                UiField<CheckBox>(dialog, "hideToTrayOnGlobalHotkey").Checked = true;
                UiField<TextBox>(dialog, "globalHotkey").Text = "Ctrl+Alt+E"; ((Button)dialog.AcceptButton!).PerformClick();
                var result = (AppSettings)settingsType.GetProperty("Result")!.GetValue(dialog)!;
                Check(dialog.DialogResult == DialogResult.OK && result.WrapTabs && result.MaximumTabRows == 5 && result.KeyBindings[1].Chord == "" &&
                    result.GlobalHotkey == "Ctrl+Alt+E" && result.HideToTrayOnGlobalHotkey, "settings apply wrap/row count, disabled key, global hotkey and tray option");
            }
            var managerType = Assembly.Load("ExplorerTabs").GetType("ExplorerTabs.App.LibraryManagerDialog", true)!;
            var sampleLibrary = new WorkspaceLibrary
            {
                Favorites = new List<FolderBookmark>
                {
                    new FolderBookmark { Name = "资料", Directory = @"C:\Docs" },
                    new FolderBookmark { Name = "项目", Directory = @"D:\Project" }
                },
                Groups = new List<SavedWorkspace>
                {
                    new SavedWorkspace { Name = "工作日", Tabs = new List<WorkspaceTab> { new WorkspaceTab { Directory = @"C:\One" }, new WorkspaceTab { Directory = @"C:\Two" } } }
                }
            };
            using (var manager = (Form)Activator.CreateInstance(managerType, sampleLibrary)!)
            {
                MakeHidden(manager);
                Check(!manager.ShowIcon && manager.Padding.All == 1 && HasWindowRegion(manager),
                    "favorites manager reuses the borderless rounded dialog chrome and 1px border ring");
                var pages = manager.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<TabControl>().Single();
                Check(pages.TabPages.Cast<TabPage>().Select(p => p.Text).SequenceEqual(new[] { "收藏窗口目录", "标签组" }),
                    "favorites manager separates folder management and group management");
                var favoritesView = UiField<ListView>(manager, "favorites"); var groupsView = UiField<ListView>(manager, "groups");
                Check(favoritesView.Items.Count == 2 && groupsView.Items.Count == 1 && favoritesView.Items[0].Text == "资料" && groupsView.Items[0].SubItems[1].Text == "2 个标签",
                    "favorites manager lists saved directories and groups from the live library");
                Check(!UiField<Button>(manager, "removeFavorite").Enabled && !UiField<Button>(manager, "openGroup").Enabled,
                    "management actions stay disabled until a row is selected");
                favoritesView.Items[1].Selected = true;
                Check(UiField<Button>(manager, "removeFavorite").Enabled, "selecting a saved directory enables its actions");
                UiField<Button>(manager, "removeFavorite").PerformClick();
                Check(favoritesView.Items.Count == 1 && (bool)managerType.GetProperty("Dirty")!.GetValue(manager)!,
                    "removing a saved directory edits the working copy and marks it dirty");
                Check(UiField<Label>(manager, "status").Text.Contains("打开条目会保存修改"),
                    "dirty manager accurately describes that opening also commits edits");
                UiField<Button>(manager, "save").PerformClick();
                var edited = (WorkspaceLibrary)managerType.GetProperty("Result")!.GetValue(manager)!;
                Check(manager.DialogResult == DialogResult.OK && edited.Favorites.Count == 1 && edited.Groups.Count == 1 && sampleLibrary.Favorites.Count == 2,
                    "saving returns the edited library and leaves the live library untouched");
            }
            var reorderLibrary = new WorkspaceLibrary
            {
                Favorites = sampleLibrary.Favorites.Select(f => f.Copy()).ToList(),
                Groups = new List<SavedWorkspace>
                {
                    new SavedWorkspace { Name = "组一", Tabs = new List<WorkspaceTab> { new WorkspaceTab { Directory = @"C:\One" } } },
                    new SavedWorkspace { Name = "组二", Tabs = new List<WorkspaceTab> { new WorkspaceTab { Directory = @"C:\Two" } } }
                }
            };
            using (var manager = (Form)Activator.CreateInstance(managerType, reorderLibrary)!)
            {
                MakeHidden(manager);
                var favoritesView = UiField<ListView>(manager, "favorites"); var groupsView = UiField<ListView>(manager, "groups");
                Check(favoritesView.AllowDrop && groupsView.AllowDrop, "favorite and group lists accept drag reordering");
                UiCall(manager, "MoveFavorite", 0, 1);
                UiCall(manager, "MoveGroup", 0, 1);
                Check(favoritesView.Items[0].Text == "项目" && favoritesView.Items[1].Text == "资料" &&
                    groupsView.Items[0].Text == "组二" && groupsView.Items[1].Text == "组一" &&
                    (bool)managerType.GetProperty("Dirty")!.GetValue(manager)!,
                    "dragging favorites and groups reorders the working library and marks it dirty");
                UiField<Button>(manager, "save").PerformClick();
                var reordered = (WorkspaceLibrary)managerType.GetProperty("Result")!.GetValue(manager)!;
                Check(manager.DialogResult == DialogResult.OK && reordered.Favorites[0].Name == "项目" &&
                    reordered.Groups[0].Name == "组二" && reorderLibrary.Groups[0].Name == "组一",
                    "saved drag order is returned for the favorite/group menus and leaves the live library untouched");
            }
            using (var manager = (Form)Activator.CreateInstance(managerType, sampleLibrary)!)
            {
                MakeHidden(manager);
                var favoritesView = UiField<ListView>(manager, "favorites");
                favoritesView.Items[1].Selected = true;
                UiField<Button>(manager, "removeFavorite").PerformClick();
                favoritesView.Items[0].Selected = true;
                UiField<Button>(manager, "openFavorite").PerformClick();
                var edited = (WorkspaceLibrary)managerType.GetProperty("Result")!.GetValue(manager)!;
                Check(manager.DialogResult == DialogResult.OK && (bool)managerType.GetProperty("Dirty")!.GetValue(manager)! &&
                    edited.Favorites.Count == 1 && sampleLibrary.Favorites.Count == 2 && managerType.GetProperty("FavoriteToOpen")!.GetValue(manager) != null,
                    "opening an edited library returns pending edits and target without changing live library");
            }
            using (var manager = (Form)Activator.CreateInstance(managerType, sampleLibrary)!)
            {
                MakeHidden(manager);
                var favoritesView = UiField<ListView>(manager, "favorites");
                favoritesView.Items[0].Selected = true;
                UiField<Button>(manager, "openFavorite").PerformClick();
                var pending = (FolderBookmark?)managerType.GetProperty("FavoriteToOpen")!.GetValue(manager);
                Check(manager.DialogResult == DialogResult.OK && pending != null && pending.Directory == @"C:\Docs" && !(bool)managerType.GetProperty("Dirty")!.GetValue(manager)!,
                    "opening a favorite only reports the pending target without marking the library dirty");
            }
            using (var manager = (Form)Activator.CreateInstance(managerType, sampleLibrary)!)
            {
                MakeHidden(manager);
                var pages = manager.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<TabControl>().Single();
                pages.SelectedIndex = 1; manager.PerformLayout();
                var groupsView = UiField<ListView>(manager, "groups");
                groupsView.Items[0].Selected = true;
                Check(UiField<Button>(manager, "openGroup").Enabled, "selecting a saved group enables its actions on the group tab");
                UiField<Button>(manager, "openGroup").PerformClick();
                var pending = (SavedWorkspace?)managerType.GetProperty("GroupToOpen")!.GetValue(manager);
                Check(manager.DialogResult == DialogResult.OK && pending != null && pending.Tabs.Count == 2,
                    "opening a group reports its full ordered directory list");
            }
            using (var manager = (Form)Activator.CreateInstance(managerType, sampleLibrary)!)
            {
                MakeHidden(manager);
                var pages = manager.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<TabControl>().Single();
                pages.SelectedIndex = 1; manager.PerformLayout();
                var groupsView = UiField<ListView>(manager, "groups");
                groupsView.Items[0].Selected = true;
                var tabView = UiField<ListView>(manager, "groupTabs");
                Check(tabView.Items.Count == 2 && tabView.Items[0].SubItems[1].Text == @"C:\One" && tabView.Items[1].SubItems[1].Text == @"C:\Two" &&
                    tabView.OwnerDraw && tabView.Columns.Count == 3 && tabView.Columns[2].Width >= 30 && tabView.AllowDrop &&
                    tabView.Items[0].SubItems.Count == 3,
                    "group editor lists ordered directories and exposes drag reorder plus a per-row delete icon column");
                using (var bitmap = new Bitmap(tabView.Width, tabView.Height))
                {
                    tabView.DrawToBitmap(bitmap, tabView.ClientRectangle);
                    var cell = tabView.Items[0].SubItems[2].Bounds; int colored = 0;
                    for (int y = cell.Top + 2; y < cell.Bottom - 2; y++)
                        for (int x = cell.Left + 2; x < cell.Right - 2; x++)
                            if (bitmap.GetPixel(x, y).ToArgb() != Color.White.ToArgb()) colored++;
                    Check(colored > 10, "group editor paints the per-row delete glyph in the last column");
                }
                tabView.Items[1].Selected = true;
                UiCall(manager, "MoveGroupTab", 0, 1);
                var editedGroup = (SavedWorkspace)groupsView.Items[0].Tag;
                Check(editedGroup.Tabs[0].Directory == @"C:\Two" && editedGroup.Tabs[1].Directory == @"C:\One" && editedGroup.ActiveIndex == 1,
                    "dragging a group entry reorders it and moves the active index to the same tab");
                tabView.Items[0].Selected = true;
                UiCall(manager, "RemoveGroupTabAt", 0);
                Check(editedGroup.Tabs.Count == 1 && editedGroup.ActiveIndex == 0,
                    "the per-row delete icon removes an entry while keeping at least one tab and a valid active index");
                UiCall(manager, "RemoveGroupTabAt", 0);
                Check(editedGroup.Tabs.Count == 1 && UiField<Label>(manager, "status").Text.Contains("至少保留 1 个"),
                    "the last group entry cannot be deleted");
                Check((bool)managerType.GetProperty("Dirty")!.GetValue(manager)!, "editing group content marks the manager dirty");
                UiField<Button>(manager, "save").PerformClick();
                var savedLibrary = (WorkspaceLibrary)managerType.GetProperty("Result")!.GetValue(manager)!;
                Check(manager.DialogResult == DialogResult.OK && savedLibrary.Groups[0].Tabs.Count == 1 &&
                    savedLibrary.Groups[0].Tabs[0].Directory == @"C:\One" && sampleLibrary.Groups[0].Tabs.Count == 2,
                    "saving group edits returns the changed group and leaves the live library untouched");
            }
            var inputType = Assembly.Load("ExplorerTabs").GetType("ExplorerTabs.App.DirectoryInputDialog", true)!;
            var promptDirectory = Path.Combine(Path.GetTempPath(), "ExplorerTabs-dir-input-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(promptDirectory);
            try
            {
                using (var input = (Form)Activator.CreateInstance(inputType, "收藏窗口目录", "")!)
                {
                    MakeHidden(input);
                    UiField<TextBox>(input, "path").Text = promptDirectory + Path.DirectorySeparatorChar;
                    ((Button)input.AcceptButton!).PerformClick();
                    Check(input.DialogResult == DialogResult.OK && (string)inputType.GetProperty("Directory")!.GetValue(input)! == promptDirectory,
                        "directory prompt accepts a manually typed path and normalizes it");
                }
                using (var input = (Form)Activator.CreateInstance(inputType, "收藏窗口目录", "")!)
                {
                    MakeHidden(input);
                    UiField<TextBox>(input, "path").Text = Path.Combine(promptDirectory, "missing");
                    ((Button)input.AcceptButton!).PerformClick();
                    Check(input.DialogResult == DialogResult.None && UiField<Label>(input, "error").Text.Contains("不存在"),
                        "directory prompt keeps invalid or missing directories inline");
                }
                var choiceType = Assembly.Load("ExplorerTabs").GetType("ExplorerTabs.App.TabDirectoryChoice", true)!;
                var choices = Array.CreateInstance(choiceType, 1);
                choices.SetValue(Activator.CreateInstance(choiceType, "当前标签", promptDirectory), 0);
                using (var input = (Form)Activator.CreateInstance(inputType, "添加窗口目录", "", choices)!)
                {
                    MakeHidden(input);
                    var combo = UiField<ComboBox>(input, "tabChoices");
                    Check(combo.Items.Count == 1, "directory prompt offers open tab directories when provided");
                    combo.SelectedIndex = 0;
                    Check(UiField<TextBox>(input, "path").Text == promptDirectory, "choosing an open tab fills the directory path");
                    ((Button)input.AcceptButton!).PerformClick();
                    Check(input.DialogResult == DialogResult.OK && (string)inputType.GetProperty("Directory")!.GetValue(input)! == promptDirectory,
                        "directory prompt accepts an open tab directory");
                }
            }
            finally { System.IO.Directory.Delete(promptDirectory); }
            using (var picker = CreatePicker())
            {
                MakeHidden(picker); Check(!picker.ShowIcon && HasWindowRegion(picker), "picker dialog removes the inherited title-bar icon and applies a small rounded region");
                Check(picker.Padding.All == 1, "picker dialog reserves the shared 1px border ring");
                using (var bitmap = new Bitmap(picker.Width, picker.Height))
                {
                    picker.DrawToBitmap(bitmap, picker.ClientRectangle);
                    Check(bitmap.GetPixel(0, bitmap.Height / 2).ToArgb() == Color.FromArgb(196, 208, 226).ToArgb(),
                        "picker dialog paints the shared border colour at its edge");
                }
                var query = UiField<TextBox>(picker, "query"); var results = UiField<ListBox>(picker, "results");
                query.Text = "项目 assets"; Check(results.Items.Count == 1 && picker.GetType().GetProperty("SelectedValue")!.GetValue(picker)!.Equals(2), "picker filters across title and path and retains exact session value");
                query.Text = "no match"; UiCall(picker, "AcceptSelection"); Check(results.Items.Count == 0 && picker.DialogResult == DialogResult.None, "no-match picker cannot activate a stale selection");
                query.Text = ""; UiCall(picker, "QueryKey", null, new KeyEventArgs(Keys.Down)); Check(results.SelectedIndex == 1, "picker arrow key selects next result");
                var message = Message.Create(IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero); UiCall(picker, "ProcessCmdKey", message, Keys.Escape); Check(picker.DialogResult == DialogResult.Cancel, "picker Esc cancels without switching tabs");
            }
        }
        private static Form CreatePicker()
        {
            var entryType = Assembly.Load("ExplorerTabs").GetType("ExplorerTabs.App.PickerEntry", true)!; var array = Array.CreateInstance(entryType, 3);
            array.SetValue(Activator.CreateInstance(entryType, "1  常用资料", @"C:\Documents", 1), 0); array.SetValue(Activator.CreateInstance(entryType, "2  项目 & 开发", @"D:\Project\Assets", 2), 1);
            array.SetValue(Activator.CreateInstance(entryType, "3  很长的标签名称与路径也可按关键字快速搜索", @"F:\Workspace\Archive", 3), 2);
            return (Form)Activator.CreateInstance(Assembly.Load("ExplorerTabs").GetType("ExplorerTabs.App.QuickPickerDialog", true)!, "搜索标签 · Ctrl+P", array)!;
        }
        private static void RenderWorkspace(string output, int width)
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            var api = new FakeWindows(); var host = new HostController(api, new FakeStore());
            using (var form = (Form)Activator.CreateInstance(MainType, host, new AppLog(Path.Combine(Path.GetTempPath(), "ExplorerTabs-render-workspace.log")), new AppSettings { WrapTabs = true }, null, new WorkspaceService())!)
            {
                form.Width = width; for (int i = 1; i <= 24; i++) { api.Alive.Add(i); var session = Add(host, i); host.RenameTab(session, i % 3 == 0 ? "美术资源 & Assets " + i : "工作空间 · 项目 " + i); }
                host.Activate(host.Sessions[1], Bounds); UiCall(form, "RefreshTabs"); RenderHiddenForm(form, output);
            }
        }
        private static void RenderPicker(string output) { Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); using (var picker = CreatePicker()) RenderHiddenForm(picker, output); }
        private static void RenderSettingsKeys(string output)
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            var type = Assembly.Load("ExplorerTabs").GetType("ExplorerTabs.App.SettingsDialog", true)!;
            using (var form = (Form)Activator.CreateInstance(type, new AppSettings(), false, true)!)
            {
                MakeHidden(form);
                var root = form.Controls.Cast<Control>().Single(c => c.GetType().Name != "DialogTitleBar");
                var keys = root.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<FlowLayoutPanel>())
                    .SelectMany(p => p.Controls.OfType<Button>()).Single(b => b.Text == "快捷键");
                keys.PerformClick();
                RenderHiddenForm(form, output);
            }
        }
        private sealed class WorkspaceStore : IWorkspaceLibraryStore
        { public WorkspaceLibrary Value = new WorkspaceLibrary(); public int Saves; public bool Fail; public WorkspaceLibrary? Read() => Value.Copy(); public void Save(WorkspaceLibrary library) { if (Fail) throw new IOException("fake disk error"); Saves++; Value = library.Copy(); } }
        private sealed class WorkspaceService : IExplorerTabService, IExplorerDirectoryService
        {
            private bool busy; public bool IsBusy => busy; public bool Reading; public bool IsReading => Reading; public bool HoldRead, HoldCreate; public long FailHandle, NextHandle = 1; public int Creates;
            public readonly Queue<Exception> CreateFailures = new Queue<Exception>();
            public readonly Dictionary<long, string> Paths = new Dictionary<long, string>(); public readonly List<string> CreatedPaths = new List<string>(); public readonly List<long[]> Exclusions = new List<long[]>();
            private TaskCompletionSource<string>? read; private TaskCompletionSource<CreatedExplorer>? create; private string heldPath = "", heldCreatePath = ""; private CancellationTokenRegistration registration;
            public Task<string> ReadDirectoryAsync(WindowIdentity identity, CancellationToken token)
            {
                token.ThrowIfCancellationRequested(); if (identity.Handle == FailHandle) return Task.FromException<string>(new IOException("virtual/missing directory"));
                string path = Paths.TryGetValue(identity.Handle, out var p) ? p : @"C:\Folder" + identity.Handle;
                if (!HoldRead) return Task.FromResult(path); heldPath = path; read = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously); registration = token.Register(() => read.TrySetCanceled()); return read.Task;
            }
            public void FinishRead() { registration.Dispose(); HoldRead = false; read!.TrySetResult(heldPath); }
            public Task<CreatedExplorer> CreateAsync(string directory, WindowIdentity? source, IReadOnlyCollection<long> attached, CancellationToken token)
            {
                Creates++; CreatedPaths.Add(directory); Exclusions.Add(attached.ToArray());
                if (CreateFailures.Count > 0) return Task.FromException<CreatedExplorer>(CreateFailures.Dequeue());
                if (!HoldCreate) return Task.FromResult(new CreatedExplorer(Identity(NextHandle++), directory)); busy = true; heldCreatePath = directory; create = new TaskCompletionSource<CreatedExplorer>(TaskCreationOptions.RunContinuationsAsynchronously); return create.Task;
            }
            public void FinishCreate() { busy = false; HoldCreate = false; create!.TrySetResult(new CreatedExplorer(Identity(NextHandle++), heldCreatePath)); }
        }
    }
}
