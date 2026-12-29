using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ExplorerTabs.Core;

namespace ExplorerTabs.App
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string stateDirectory = ProductIdentity.GetStateDirectory(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            var log = new AppLog(Path.Combine(stateDirectory, "host.log"));
            if (args.Length > 0 && args[0] == "--diagnose")
            {
                try
                {
                    string output = args.Length > 1 ? Path.GetFullPath(args[1]) : Path.Combine(stateDirectory, "diagnostics.txt");
                    var text = new StringBuilder();
                    text.AppendLine("ExplorerTabs read-only diagnostics " + DateTimeOffset.Now.ToString("O"));
                    text.AppendLine("OS " + Environment.OSVersion + "; x64=" + Environment.Is64BitProcess);
                    foreach (var window in NativeWindowApi.DiscoverExplorers())
                    {
                        text.AppendLine(window.ToString());
                        text.AppendLine(WindowDiagnostics.Capture(window, true));
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                    File.WriteAllText(output, text.ToString(), Encoding.UTF8);
                    return 0;
                }
                catch (Exception error) { log.Write("Diagnostics failed", error); return 1; }
            }
            if (args.Length > 0)
            {
                MessageBox.Show("用法：ExplorerTabs.exe [--diagnose [输出文件]]", "ExplorerTabs");
                return 1;
            }

            string user = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
            using (var mutex = new Mutex(false, ProductIdentity.GetMutexName(user)))
            {
                bool acquired;
                try { acquired = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired)
                {
                    bool activated = TryActivateRunningInstance(user, out bool acknowledged, out bool messagePosted);
                    log.Write("Secondary launch; activation signal=" + activated + "; message=" + messagePosted + "; acknowledged=" + acknowledged);
                    if (activated) return 0;
                    MessageBox.Show("已有宿主（当前版或旧版）在运行。请先在该程序中分离窗口并退出。", "ExplorerTabs");
                    return 1;
                }
                MainForm? form = null;
                bool messageLoopStarted = false;
                bool cleanExit = false;
                try
                {
                    // Match the first existing Explorer's context. Every attach still validates its own context.
                    NativeWindowApi.MatchThreadDpiToExplorer();
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                    AttachCrashHandlers(stateDirectory, log);
                    bool previousAbnormal = CheckPreviousRunAbnormal(stateDirectory, log);
                    WriteRunMarker(stateDirectory, log);
                    if (previousAbnormal)
                    {
                        log.Write("Previous run ended without a clean shutdown marker; see host.log / crash.log");
                        WriteCrashReport(stateDirectory, log, "Previous run ended without a clean shutdown marker (no fatal exception captured).", null);
                    }
                    var journal = new RecoveryJournal(Path.Combine(stateDirectory, "recovery.json"));
                    if (!RecoverBeforeStartup(journal, log, out var startupReport)) { cleanExit = true; return 1; }
                    IAppSettingsStore? preferences = new AppSettingsStore(Path.Combine(stateDirectory, "settings.json"));
                    var settings = new AppSettings();
                    try { settings = preferences.Read() ?? settings; }
                    catch (Exception error)
                    {
                        log.Write("Settings invalid/unreadable; preserved without automatic overwrite", error);
                        preferences = null;
                        MessageBox.Show("设置文件无法读取，将使用默认设置且本次不自动覆盖原文件。\n" +
                            "窗口恢复日志不受影响。请备份并检查 settings.json 后重启。\n\n" + error.Message,
                            "ExplorerTabs 设置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    form = new MainForm(new HostController(CreateWindowApi(log), journal), log, settings, preferences,
                        new StaExplorerTabService(() => new ShellExplorerBackend(message => log.Write(message))));
                    IWorkspaceLibraryStore? workspaceStore = new WorkspaceLibraryStore(Path.Combine(stateDirectory, "workspace.json"));
                    var workspace = new WorkspaceLibrary();
                    try { workspace = workspaceStore.Read() ?? workspace; }
                    catch (Exception error)
                    {
                        log.Write("Workspace invalid/unreadable; original preserved, persistence disabled", error); workspaceStore = null;
                        MessageBox.Show("窗口记录库无法读取，原文件保留且本次不自动覆盖。收藏 / 标签组 / 窗口记录保存暂不可用。\n请备份并检查 workspace.json 后重启。\n\n" + error.Message,
                            "ExplorerTabs 窗口记录库", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    if (startupReport != null) form.ConfigureStartupRecovery(startupReport.Missing.Count);
                    form.ConfigureLibrary(workspaceStore, workspace);
                    IRecentWindowStore? recentStore = new RecentWindowStore(Path.Combine(stateDirectory, "recent-windows.json"));
                    var recentHistory = new RecentWindowHistory();
                    try { recentHistory = recentStore.Read() ?? recentHistory; }
                    catch (Exception error)
                    {
                        log.Write("Recent window history invalid/unreadable; original preserved, history persistence disabled", error);
                        recentStore = null;
                    }
                    form.ConfigureRecentWindows(recentStore, recentHistory);
                    if (previousAbnormal)
                    {
                        log.Write("Showing previous abnormal exit notice.");
                        MessageBox.Show(
                            "上次 ExplorerTabs 未正常退出（可能崩溃或被强制结束）。\n\n" +
                            "日志：" + log.FilePath + "\n崩溃报告：" + CrashLogPath(stateDirectory) + "\n\n" +
                            "重新打开后可在“窗口记录与恢复 → 最近打开的窗口…”中勾选之前的窗口目录恢复。",
                            "ExplorerTabs 异常退出", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    Application.ThreadException += (_, e) =>
                    {
                        log.Write("Unhandled UI exception", e.Exception);
                        WriteCrashReport(stateDirectory, log, "UI thread exception (handled; host continues).", e.Exception);
                        form.ReportError("发生异常，程序未退出。请先分离所有窗口。", e.Exception);
                    };
                    // A second launch wakes this listener instead of showing the old "already
                    // running" message, so a host hidden to the tray can always be restored.
                    using (var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ProductIdentity.GetShowEventName(user)))
                    using (var shownEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ProductIdentity.GetShownEventName(user)))
                    using (var stopListening = new ManualResetEventSlim(false))
                    {
                        var listener = new Thread(() =>
                        {
                            log.Write("Activation listener started");
                            try
                            {
                                while (!stopListening.IsSet && showEvent.WaitOne(500))
                                {
                                    try { form?.ShowFromSecondInstance(() => shownEvent.Set()); }
                                    catch (Exception error)
                                    {
                                        log.Write("Activation listener dispatch failed", error);
                                        try { shownEvent.Set(); } catch (ObjectDisposedException) { }
                                    }
                                }
                            }
                            catch (Exception error) { log.Write("Activation listener stopped", error); }
                        }) { IsBackground = true, Name = "ExplorerTabs activation listener" };
                        listener.Start();
                        try
                        {
                            messageLoopStarted = true;
                            Application.Run(form);
                        }
                        finally
                        {
                            stopListening.Set(); showEvent.Set(); listener.Join(1500);
                        }
                    }
                    cleanExit = true;
                    return 0;
                }
                catch (Exception error)
                {
                    log.Write(messageLoopStarted ? "Run failed" : "Startup failed", error);
                    WriteCrashReport(stateDirectory, log, messageLoopStarted ? "Run failed (caught exception)." : "Startup failed (caught exception).", error);
                    // This is only a best effort, not a crash recovery guarantee.
                    form?.EmergencyDetach();
                    MessageBox.Show(error.Message + "\n日志：" + log.FilePath, messageLoopStarted ? "ExplorerTabs 运行异常" : "ExplorerTabs 启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    cleanExit = true;
                    return 1;
                }
                finally
                {
                    if (cleanExit) ClearRunMarker(stateDirectory);
                    mutex.ReleaseMutex();
                }
            }
        }

        [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);
        private const int AsfwAny = -1;

        private static bool TryActivateRunningInstance(string user, out bool acknowledged, out bool messagePosted)
        {
            acknowledged = false;
            // Independent of the event listener: also raise the host window directly and
            // post a registered message so a busy UI queue cannot swallow the request.
            messagePosted = TryPostActivationMessage();
            try
            {
                using (var showEvent = EventWaitHandle.OpenExisting(ProductIdentity.GetShowEventName(user)))
                using (var shownEvent = EventWaitHandle.OpenExisting(ProductIdentity.GetShownEventName(user)))
                {
                    // The newly launched process received the user's input, so it can grant the
                    // already-running host permission to take the foreground window.
                    AllowSetForegroundWindow(AsfwAny);
                    showEvent.Set();
                    // Stay alive briefly so the foreground permission remains valid while the
                    // host restores and activates its window.
                    acknowledged = shownEvent.WaitOne(2500);
                    return true;
                }
            }
            catch (WaitHandleCannotBeOpenedException) { return messagePosted; }
            catch (UnauthorizedAccessException) { return messagePosted; }
        }

        private static bool TryPostActivationMessage()
        {
            IntPtr host = FindRunningHostWindow();
            if (host == IntPtr.Zero) return false;
            NativeWindowApi.ActivateHostWindow(host);
            return NativeWindowApi.PostActivationMessage(host);
        }

        private static IntPtr FindRunningHostWindow()
        {
            int self = Process.GetCurrentProcess().Id;
            foreach (var process in Process.GetProcessesByName("ExplorerTabs"))
            {
                try
                {
                    if (process.Id == self) continue;
                    // Enumerate by process id so a tray-hidden host (MainWindowHandle == 0)
                    // can still be found; the largest ownerless window is our main form.
                    IntPtr hwnd = NativeWindowApi.FindHostWindow(process.Id);
                    if (hwnd != IntPtr.Zero) return hwnd;
                }
                catch (InvalidOperationException) { }
                finally { process.Dispose(); }
            }
            return IntPtr.Zero;
        }

        private static NativeWindowApi CreateWindowApi(AppLog log) => new NativeWindowApi(
            warning: message => log.Write("Presentation warning: " + message), trace: message => log.Write("Native: " + message));

        private static bool RecoverBeforeStartup(RecoveryJournal journal, AppLog log, out RecoveryReport? startupReport)
        {
            return ExecuteStartupRecovery(journal, CreateWindowApi(log),
                previous => MessageBox.Show(
                    "检测到上次未完成的窗口恢复记录（" + previous.Windows.Count + " 个）。\n\n" +
                    "是否尝试将仍存活且身份匹配的窗口恢复到接管前的位置和状态？\n" +
                    "已消失或身份不匹配的原窗口不会被恢复。选择“否”将保留记录并退出，不会接管新窗口。\n\n" + journal.FilePath,
                    "ExplorerTabs 恢复", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes,
                report => MessageBox.Show(StartupRecoveryDetails(report), "ExplorerTabs 恢复结果", MessageBoxButtons.OK,
                    report.Errors.Count > 0 ? MessageBoxIcon.Error : report.Missing.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information),
                message => log.Write(message), out startupReport);
        }

        internal static bool ExecuteStartupRecovery(RecoveryJournal journal, IWindowApi windows,
            Func<RecoveryDocument, bool> confirm, Action<RecoveryReport> showReport, Action<string> log,
            out RecoveryReport? startupReport)
        {
            startupReport = null;
            var previous = journal.Read();
            if (previous == null || previous.Windows.Count == 0) return true;
            if (RecoveryJournal.OwnerIsRunning(previous))
                throw new InvalidOperationException("恢复日志的原宿主仍在运行。为安全起见不启动第二个宿主。");
            if (journal.TryClearAllMissing(previous, windows, out var fastReport))
            {
                startupReport = fastReport;
                log("startup.recovery.all-missing; " + fastReport!.Summary + " Missing=" + string.Join(" | ", fastReport.Missing));
                return true; // The main UI presents the notice; no confirmation or result MessageBox.
            }
            if (!confirm(previous)) return false;
            var report = journal.Recover(previous, windows);
            log(report.Summary + " Missing=" + string.Join(" | ", report.Missing) + "; Errors=" + string.Join(" | ", report.Errors));
            showReport(report);
            return report.Errors.Count == 0;
        }

        internal static string StartupRecoveryDetails(RecoveryReport report)
        {
            string details = report.Summary;
            if (report.Missing.Count > 0)
                details += "\n\n以下原窗口已失效（已消失或身份不匹配）：\n" + string.Join("\n", report.Missing) +
                    "\n\n本次没有重新打开窗口目录，也不能恢复原窗口的选择、滚动或导航历史。" +
                    "如需继续，请在主界面的“窗口记录与恢复”中显式重新打开已保存的窗口目录；窗口目录快照不等于原窗口状态。";
            if (report.Errors.Count > 0)
                details += "\n\n以下窗口恢复失败，记录已保留。请不要删除恢复日志：\n" + string.Join("\n", report.Errors);
            return details;
        }

        private static void AttachCrashHandlers(string stateDirectory, AppLog log)
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                string header = "Fatal unhandled exception; terminating=" + e.IsTerminating;
                var error = e.ExceptionObject as Exception;
                try
                {
                    log.Write(header, error);
                    if (error == null) log.Write("Unhandled exception object: " + e.ExceptionObject);
                }
                catch { }
                WriteCrashReport(stateDirectory, log, header, error ?? new Exception(e.ExceptionObject?.ToString() ?? "Unknown exception object"));
            };
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                try { log.Write("Unobserved task exception", e.Exception); } catch { }
                e.SetObserved();
            };
        }

        private static string CrashLogPath(string stateDirectory) => Path.Combine(stateDirectory, "crash.log");

        private static string RunMarkerPath(string stateDirectory) => Path.Combine(stateDirectory, "running.state");

        private static bool CheckPreviousRunAbnormal(string stateDirectory, AppLog log)
        {
            string marker = RunMarkerPath(stateDirectory);
            try
            {
                if (!File.Exists(marker)) return false;
                var lines = File.ReadAllLines(marker);
                if (lines.Length < 2 || !int.TryParse(lines[0], out int pid) || !long.TryParse(lines[1], out long ticks))
                {
                    log.Write("Previous run marker is malformed; treating previous exit as abnormal");
                    return true;
                }
                try
                {
                    using (var process = Process.GetProcessById(pid))
                    {
                        if (process.HasExited) return true;
                        return process.StartTime.ToUniversalTime().Ticks != ticks;
                    }
                }
                catch (ArgumentException) { return true; }
                catch (InvalidOperationException) { return true; }
                catch (System.ComponentModel.Win32Exception) { return false; } // Unknown process state: avoid a false alarm.
            }
            catch (Exception error)
            {
                log.Write("Previous run marker could not be read", error);
                return false;
            }
        }

        private static void WriteRunMarker(string stateDirectory, AppLog log)
        {
            try
            {
                Directory.CreateDirectory(stateDirectory);
                using (var process = Process.GetCurrentProcess())
                    File.WriteAllLines(RunMarkerPath(stateDirectory),
                        new[] { process.Id.ToString(), process.StartTime.ToUniversalTime().Ticks.ToString() }, new UTF8Encoding(false));
            }
            catch (Exception error) { log.Write("Run marker could not be written", error); }
        }

        private static void ClearRunMarker(string stateDirectory)
        {
            try
            {
                string marker = RunMarkerPath(stateDirectory);
                if (File.Exists(marker)) File.Delete(marker);
            }
            catch { }
        }

        private static void WriteCrashReport(string stateDirectory, AppLog log, string header, Exception? error)
        {
            try
            {
                var text = new StringBuilder();
                text.AppendLine("==== " + DateTimeOffset.Now.ToString("O") + " ====");
                text.AppendLine(header);
                if (error != null) text.AppendLine(error.ToString());
                try
                {
                    if (File.Exists(log.FilePath))
                    {
                        text.AppendLine("---- host.log tail ----");
                        text.AppendLine(ReadLogTail(log.FilePath, 80));
                    }
                }
                catch { }
                string path = CrashLogPath(stateDirectory);
                Directory.CreateDirectory(stateDirectory);
                if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024)
                {
                    string previous = path + ".old";
                    if (File.Exists(previous)) File.Delete(previous);
                    File.Move(path, previous);
                }
                using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(text.ToString());
                    writer.Flush();
                    stream.Flush(true);
                }
            }
            catch { /* Crash diagnostics must never mask the original failure. */ }
        }

        private static string ReadLogTail(string path, int maxLines)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                var lines = new Queue<string>();
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (lines.Count == maxLines) lines.Dequeue();
                    lines.Enqueue(line);
                }
                return string.Join(Environment.NewLine, lines);
            }
        }
    }
}
