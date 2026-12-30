using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using YamlDotNet.Serialization;

namespace Phidgets2Prosim
{
    /// <summary>
    /// Remembers where a window was and how big, in window.yaml next to config.yaml (its own file: it belongs to this PC's
    /// monitors, not to the cockpit's config). Never reads the position of a minimized window: Windows parks those at
    /// -32000, -32000. A saved position no monitor shows any more opens centered on the main monitor instead.
    /// <see cref="Reset"/> goes back to the default; it is also on the window's system menu (Shift + right-click on the
    /// taskbar button), which can be reached when the window itself can't be seen.
    /// </summary>
    internal sealed class WindowPlacement : NativeWindow
    {
        internal const string FileName = "window.yaml";

        public sealed class Saved
        {
            public int Left { get; set; }
            public int Top { get; set; }
            public int Width { get; set; }
            public int Height { get; set; }
            public bool Maximized { get; set; }     // the bounds are then those it goes back to

            internal Rectangle Bounds => new Rectangle(Left, Top, Width, Height);

            internal bool SameAs(Saved o) => o != null && Bounds == o.Bounds && Maximized == o.Maximized;
        }

        private readonly Form _form;
        private readonly Action<string> _error;
        private readonly string _path = Path.GetFullPath(FileName);
        private Size _defaultSize;
        private Saved _last;      // what is in the file, or where the window was put: only a change from it is saved

        public WindowPlacement(Form form, Action<string> error)
        {
            _form = form;
            _error = error;
            form.HandleCreated   += (s, e) => { AssignHandle(form.Handle); AddMenuItem(); };
            form.HandleDestroyed += (s, e) => ReleaseHandle();
            form.Load        += (s, e) => Restore();      // sized by now, but not on the screen yet
            form.ResizeEnd   += (s, e) => Save();         // moved or resized: kept even if it is minimized before it is closed
            form.FormClosing += (s, e) => Save();         // (maximizing has no ResizeEnd)
        }

        private void Restore()
        {
            _defaultSize = _form.Size;
            var saved = Read();
            var areas = WorkingAreas();
            _form.StartPosition = FormStartPosition.Manual;
            if (saved == null) _form.Bounds = Centered(_defaultSize, areas[0]);
            else
            {
                _form.Bounds = Fit(saved.Bounds, _form.MinimumSize, areas);
                if (saved.Maximized) _form.WindowState = FormWindowState.Maximized;
            }
            // A window that had to be moved is not saved until the user moves it: with the monitor back, it opens there again
            _last = Current();
        }

        /// <summary>The default size, centered on the main monitor; forgets the saved position.</summary>
        public void Reset()
        {
            _form.WindowState = FormWindowState.Normal;
            _form.Bounds = Centered(_defaultSize, WorkingAreas()[0]);
            _form.Activate();
            _last = Current();
            try { File.Delete(_path); }
            catch (Exception ex) { _error("Could not delete " + FileName + ": " + ex.Message); }
        }

        internal void Save()
        {
            var now = Current();
            if (_last == null || now == null || now.SameAs(_last)) return;    // not shown yet, minimized, or not moved
            try
            {
                File.WriteAllText(_path, new SerializerBuilder().ConfigureDefaultValuesHandling(DefaultValuesHandling.Preserve).Build().Serialize(now));
                _last = now;
            }
            catch (Exception ex) { _error("Could not save the window position: " + ex.Message); }
        }

        // Null while minimized
        private Saved Current()
        {
            if (_form.WindowState == FormWindowState.Minimized) return null;
            bool max = _form.WindowState == FormWindowState.Maximized;
            var b = max ? _form.RestoreBounds : _form.Bounds;
            if (max)
            {
                // Win+Shift+arrow moves a maximized window to another monitor, but not the bounds it goes back to
                var screen = Screen.FromControl(_form);
                if (!screen.Equals(Screen.FromRectangle(b))) b = Centered(b.Size, screen.WorkingArea);
            }
            return new Saved { Left = b.Left, Top = b.Top, Width = b.Width, Height = b.Height, Maximized = max };
        }

        private Saved Read()
        {
            try
            {
                return File.Exists(_path)
                    ? new DeserializerBuilder().IgnoreUnmatchedProperties().Build().Deserialize<Saved>(File.ReadAllText(_path))
                    : null;
            }
            catch (Exception ex)
            {
                _error("Could not read " + FileName + ", using the default window position: " + ex.Message);
                return null;
            }
        }

        // The main monitor first
        private static List<Rectangle> WorkingAreas()
            => Screen.AllScreens.OrderByDescending(s => s.Primary).Select(s => s.WorkingArea).ToList();

        /// <summary>The saved bounds as they are when enough of the title bar shows to drag the window, else centered on the main monitor.</summary>
        internal static Rectangle Fit(Rectangle saved, Size minimum, IReadOnlyList<Rectangle> areas)
        {
            var size = new Size(Math.Max(saved.Width, minimum.Width), Math.Max(saved.Height, minimum.Height));
            var titleBar = new Rectangle(saved.Left, saved.Top, size.Width, 30);
            bool reachable = areas.Any(a =>
            {
                var seen = Rectangle.Intersect(a, titleBar);
                return seen.Width >= 150 && seen.Height >= 15;
            });
            return reachable ? new Rectangle(saved.Location, size) : Centered(size, areas[0]);
        }

        // Made smaller when it does not fit
        internal static Rectangle Centered(Size size, Rectangle area)
        {
            int w = Math.Min(size.Width, area.Width), h = Math.Min(size.Height, area.Height);
            return new Rectangle(area.Left + (area.Width - w) / 2, area.Top + (area.Height - h) / 2, w, h);
        }

        // ── System menu ──────────────────────────────────────────────────────────
        private const int WM_SYSCOMMAND = 0x0112;
        internal const int ResetCommand = 0x1000;      // ours: below 0xF000, and the low 4 bits are Windows' own
        private const uint MF_SEPARATOR = 0x0800;

        private void AddMenuItem()
        {
            IntPtr menu = GetSystemMenu(_form.Handle, false);
            if (menu == IntPtr.Zero) return;
            AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null);
            AppendMenu(menu, 0, (UIntPtr)ResetCommand, "Reset window position");
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_SYSCOMMAND && ((int)(long)m.WParam & 0xFFF0) == ResetCommand) { Reset(); return; }
            base.WndProc(ref m);
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetSystemMenu(IntPtr hWnd, bool bRevert);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string lpNewItem);
    }
}
