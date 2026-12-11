using System;
using System.Drawing;
using System.Windows.Forms;
using ExplorerTabs.Core;

namespace ExplorerTabs.App
{
    internal sealed partial class MainForm
    {
        private bool hotkeyRegistrationActive;
        private void ApplyGlobalHotkey(string? chord)
        {
            if (!hotkeyRegistrationActive || !IsHandleCreated) return;
            if (!globalHotkeys.Apply(Handle, chord, out string? error))
            {
                log.Write("Global hotkey registration failed; chord=" + (chord ?? "") + "; " + error);
                if (!string.IsNullOrWhiteSpace(chord)) status.Text = "全局快捷键未注册：" + error;
                return;
            }
            if (!string.IsNullOrWhiteSpace(chord)) log.Write("Global hotkey registered: " + globalHotkeys.Current);
        }
        private string? CheckGlobalHotkey(string chord)
        {
            if (!IsHandleCreated) return null;
            if (string.Equals(chord, globalHotkeys.Current, StringComparison.OrdinalIgnoreCase)) return null;
            return globalHotkeys.Probe(Handle, chord);
        }
        internal void ToggleHostVisibility()
        {
            if (closing || exitPreparing || IsDisposed) return;
            var action = GlobalHotkeyPolicy.Decide(Visible, WindowState == FormWindowState.Minimized,
                TabKeyboardHook.IsTargetForeground(Handle, controller.Active), settings.HideToTrayOnGlobalHotkey);
            // A modal app dialog must stay visible. Minimizing the host hides its owned
            // dialog and makes WinForms end ShowDialog early (DialogResult.Cancel); hiding
            // only the host leaves the dialog orphaned. So while modal, the hotkey only
            // brings the host and its dialog forward.
            if (modalDepth > 0 && action != GlobalHotkeyAction.ShowHost) return;
            switch (action)
            {
                case GlobalHotkeyAction.HideToTray: HideHostToTray(); break;
                case GlobalHotkeyAction.MinimizeHost: MinimizeHostForHotkey(); break;
                default: ShowHostFromHotkey(); break;
            }
        }
        private void MinimizeHostForHotkey()
        {
            CaptureWindowPlacement(true);
            try { controller.SetActiveVisible(false); } catch (Exception error) { log.Write("Minimize active window for hotkey failed", error); }
            WindowState = FormWindowState.Minimized;
            SyncShortcutScope();
            SyncTrayIcon();
            log.Write("Host minimized by global hotkey");
        }
        /// <summary>Hides the host and the active Explorer without closing or detaching any session.</summary>
        private void HideHostToTray()
        {
            CaptureWindowPlacement(true);
            try { controller.SetActiveVisible(false); } catch (Exception error) { log.Write("Hide active window for hotkey failed", error); }
            Hide();
            SyncShortcutScope();
            ShowTrayIcon();
            log.Write("Host hidden to system tray");
        }
        private void ShowHostFromHotkey()
        {
            if (IsDisposed) return;
            if (!Visible) Show();
            RestoreHostWindowState();
            Activate();
            // ShowDialog owns the dialog as a separate top-level window. Activating only the
            // host leaves the dialog behind other applications, so promote it explicitly.
            // Do not call Show() here: ShowDialog sets Form.Modal and Form.Show() rejects it.
            foreach (Form owned in OwnedForms)
            {
                if (owned.IsDisposed || owned.WindowState == FormWindowState.Minimized) continue;
                owned.Activate();
                break;
            }
            try { if (CanPresentExplorer) { controller.SetActiveVisible(true); controller.LayoutActive(CurrentBounds(), true); } }
            catch (Exception error) { log.Write("Restore active window from hotkey failed", error); }
            SyncShortcutScope();
            SyncTrayIcon();
            log.Write("Host shown");
        }
        internal void ShowFromSecondInstance(Action? completed = null)
        {
            if (IsDisposed || Disposing) { completed?.Invoke(); return; }
            log.Write("Second launch activation requested");
            // Do not wait for the UI queue: a long native operation must not make the
            // second launch look ignored. Raise the OS window first, then update state.
            try
            {
                if (IsHandleCreated)
                {
                    bool raised = NativeWindowApi.ActivateHostWindow(Handle);
                    log.Write("Second launch foreground raised=" + raised);
                }
            }
            catch (Exception error) { log.Write("Second launch foreground failed", error); }
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (!IsDisposed && !Disposing && !closing && !exitPreparing) ShowHostFromHotkey();
                    completed?.Invoke();
                }));
            }
            catch (InvalidOperationException) { completed?.Invoke(); }
        }
        /// <summary>User close gestures hide instead of exiting while the tray preference is on.
        /// Programmatic close (menus, package close, Windows shutdown) still uses WM_CLOSE.</summary>
        private void RequestUserClose()
        {
            if (settings.HideToTrayOnGlobalHotkey)
            {
                if (CanHideToTrayNow()) HideHostToTray();
                return;
            }
            if (IsDisposed || !Visible || closing || exitPreparing || disposingUi) return;
            RequestExitByClosingSessions();
        }
        private bool CanHideToTrayNow() =>
            !IsDisposed && Visible && !closing && !exitPreparing && !disposingUi && modalDepth == 0;
        private void SyncTrayIcon()
        {
            // Never remove the only way back while the host is hidden.
            if (settings.HideToTrayOnGlobalHotkey || !Visible) ShowTrayIcon();
            else HideTrayIcon();
        }
        private void ShowTrayIcon()
        {
            if (tray == null)
            {
                tray = new NotifyIcon { Icon = applicationIcon ?? SystemIcons.Application, Text = "ExplorerTabs", Visible = false };
                tray.ContextMenuStrip = CreateTrayMenu();
                tray.DoubleClick += (_, __) => QueueMenuAction(ShowHostFromHotkey);
            }
            tray.Visible = true;
        }
        private ContextMenuStrip CreateTrayMenu()
        {
            var menu = new ContextMenuStrip(); HostTheme.StyleMenu(menu);
            PopulateTrayMenu(menu);
            menu.Opening += (_, __) => PopulateTrayMenu(menu);
            return menu;
        }
        private void PopulateTrayMenu(ContextMenuStrip menu)
        {
            while (menu.Items.Count > 0) menu.Items[0].Dispose();
            var show = menu.Items.Add("显示 ExplorerTabs", null, (_, __) => QueueMenuAction(ShowHostFromHotkey));
            show.Enabled = !closing && !exitPreparing && !disposingUi;
            menu.Items.Add(new ToolStripSeparator());
            AddExitMenuItems(menu);
        }
        private void HideTrayIcon() { if (tray != null) tray.Visible = false; }
        private void DisposeTray()
        {
            if (tray == null) return;
            tray.Visible = false;
            tray.ContextMenuStrip?.Dispose();
            tray.Dispose();
            tray = null;
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            globalHotkeys.Unregister();
            base.OnHandleDestroyed(e);
        }
    }
}
