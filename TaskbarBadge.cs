using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// A red dot over the app's taskbar button (the Windows overlay icon), shown while there is something to look at,
    /// e.g. errors in the log nobody has seen yet. No count: only that it happened.
    /// Windows hides overlay icons when the taskbar uses small buttons; on a system without a taskbar this does nothing.
    /// </summary>
    internal sealed class TaskbarBadge : NativeWindow, IDisposable
    {
        private readonly Form _form;
        private readonly Icon _icon;
        private ITaskbarList3 _taskbar;
        private bool _shown;
        private bool _disposed;

        // Sent when Explorer (re)creates the taskbar button: after Explorer restarts the overlay is gone and is set again
        private static readonly int TaskbarButtonCreated = RegisterWindowMessage("TaskbarButtonCreated");

        public TaskbarBadge(Form form)
        {
            _form = form;
            _icon = DrawDot(UiLog.ErrorColor);
            if (form.IsHandleCreated) AssignHandle(form.Handle);
            form.HandleCreated += (s, e) => AssignHandle(form.Handle);
            form.HandleDestroyed += (s, e) => ReleaseHandle();
        }

        /// <summary>Shows or hides the dot. Call on the UI thread.</summary>
        public void Show(bool show)
        {
            if (_shown == show) return;
            _shown = show;
            Apply();
        }

        private void Apply()
        {
            if (_disposed || !_form.IsHandleCreated) return;
            try
            {
                if (_taskbar == null)
                {
                    var tb = (ITaskbarList3)new TaskbarList();
                    tb.HrInit();
                    _taskbar = tb;
                }
                _taskbar.SetOverlayIcon(_form.Handle, _shown ? _icon.Handle : IntPtr.Zero, _shown ? "Errors in the log" : null);
            }
            catch
            {
                // No taskbar (e.g. Explorer not running): the badge is a convenience, never an error
            }
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == TaskbarButtonCreated) Apply();
        }

        // A filled dot with a white ring so it stands out on dark and light taskbars
        private static Icon DrawDot(Color color)
        {
            using (var bmp = new Bitmap(16, 16))
            {
                using (var g = Graphics.FromImage(bmp))
                using (var fill = new SolidBrush(color))
                using (var ring = new Pen(Color.White, 1.5f))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    g.FillEllipse(fill, 2, 2, 12, 12);
                    g.DrawEllipse(ring, 2, 2, 12, 12);
                }
                IntPtr h = bmp.GetHicon();
                // Icon.FromHandle does not own the handle: clone it into an icon that does, then free the original
                using (var temp = Icon.FromHandle(h))
                {
                    var owned = (Icon)temp.Clone();
                    DestroyIcon(h);
                    return owned;
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { if (_shown && _form.IsHandleCreated) _taskbar?.SetOverlayIcon(_form.Handle, IntPtr.Zero, null); } catch { }
            if (_taskbar != null) { try { Marshal.ReleaseComObject(_taskbar); } catch { } _taskbar = null; }
            ReleaseHandle();
            _icon.Dispose();
        }

        // ── Win32 / COM ──────────────────────────────────────────────────────────

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegisterWindowMessage(string name);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);

        [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090"), ClassInterface(ClassInterfaceType.None)]
        private class TaskbarList { }

        // Methods in vtable order up to SetOverlayIcon (ITaskbarList, ITaskbarList2, then ITaskbarList3)
        [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ITaskbarList3
        {
            void HrInit();
            void AddTab(IntPtr hwnd);
            void DeleteTab(IntPtr hwnd);
            void ActivateTab(IntPtr hwnd);
            void SetActiveAlt(IntPtr hwnd);
            void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
            void SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
            void SetProgressState(IntPtr hwnd, int flags);
            void RegisterTab(IntPtr hwndTab, IntPtr hwndMdi);
            void UnregisterTab(IntPtr hwndTab);
            void SetTabOrder(IntPtr hwndTab, IntPtr hwndInsertBefore);
            void SetTabActive(IntPtr hwndTab, IntPtr hwndMdi, uint reserved);
            void ThumbBarAddButtons(IntPtr hwnd, uint count, IntPtr buttons);
            void ThumbBarUpdateButtons(IntPtr hwnd, uint count, IntPtr buttons);
            void ThumbBarSetImageList(IntPtr hwnd, IntPtr imageList);
            void SetOverlayIcon(IntPtr hwnd, IntPtr hIcon, [MarshalAs(UnmanagedType.LPWStr)] string description);
        }
    }
}
