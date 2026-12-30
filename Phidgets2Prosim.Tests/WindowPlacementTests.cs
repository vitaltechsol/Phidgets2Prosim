using System;
using System.Drawing;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    public class WindowPlacementTests
    {
        private static readonly Rectangle Main = new Rectangle(0, 0, 1920, 1040);
        private static readonly Rectangle Left = new Rectangle(-1920, 0, 1920, 1040);
        private static readonly Size Min = new Size(1024, 700);

        private static Rectangle Fit(Rectangle r, params Rectangle[] areas) => WindowPlacement.Fit(r, Min, areas);

        // ── Where a saved position opens ─────────────────────────────────────

        [Fact]
        public void A_position_on_any_monitor_is_kept()
        {
            var second = new Rectangle(-1500, 100, 1100, 800);
            Assert.Equal(second, Fit(second, Main, Left));
            var partlyOff = new Rectangle(1700, 900, 1100, 800);     // the title bar can still be dragged
            Assert.Equal(partlyOff, Fit(partlyOff, Main));
            var across = new Rectangle(-1800, 0, 3600, 1000);
            Assert.Equal(across, Fit(across, Main, Left));
        }

        [Theory]
        [InlineData(-1500, 100)]        // that monitor is gone
        [InlineData(-32000, -32000)]    // where Windows parks a minimized window
        [InlineData(1900, 100)]         // a sliver of the title bar
        [InlineData(100, -400)]         // only the bottom of the window shows
        [InlineData(100, 1035)]
        public void A_position_nobody_can_reach_opens_centered_on_the_main_monitor(int x, int y)
            => Assert.Equal(new Rectangle(410, 120, 1100, 800), Fit(new Rectangle(x, y, 1100, 800), Main));

        [Fact]
        public void The_size_is_never_under_the_minimum_and_a_moved_window_fits_the_monitor()
        {
            Assert.Equal(new Rectangle(10, 10, 1024, 700), Fit(new Rectangle(10, 10, 0, -5), Main));
            Assert.Equal(Main, Fit(new Rectangle(9000, 0, 4000, 3000), Main));
        }

        // ── A real window ────────────────────────────────────────────────────

        private static void Sta(Action test)
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try { using (new TempWorkDir()) test(); }
                catch (Exception ex) { error = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
        }

        private static void Shown(Action<Form, WindowPlacement> test)
        {
            using (var form = new Form { Size = new Size(500, 400), ShowInTaskbar = false, Opacity = 0 })
            {
                var placement = new WindowPlacement(form, m => throw new InvalidOperationException(m));
                form.Show();
                test(form, placement);
                form.Close();
            }
        }

        private static Rectangle Area => Screen.PrimaryScreen.WorkingArea;
        private static Rectangle Default => WindowPlacement.Centered(new Size(500, 400), Area);
        private static Rectangle Moved => new Rectangle(Area.Left + 40, Area.Top + 50, 620, 440);

        [Fact]
        public void The_window_opens_where_it_was_closed() => Sta(() =>
        {
            Shown((f, p) => { Assert.Equal(Default, f.Bounds); f.Bounds = Moved; });
            Shown((f, p) => Assert.Equal(Moved, f.Bounds));
        });

        [Fact]
        public void A_window_that_was_not_moved_saves_nothing() => Sta(() =>
        {
            Shown((f, p) => { });
            Assert.False(File.Exists(WindowPlacement.FileName));
        });

        [Fact]
        public void Closing_it_minimized_keeps_the_last_position() => Sta(() =>
        {
            Shown((f, p) =>
            {
                f.Bounds = Moved;
                p.Save();                    // as when the move ends
                f.WindowState = FormWindowState.Minimized;
            });
            Shown((f, p) =>
            {
                Assert.Equal(FormWindowState.Normal, f.WindowState);
                Assert.Equal(Moved, f.Bounds);
            });
        });

        [Fact]
        public void A_maximized_window_opens_maximized_and_goes_back_to_its_size() => Sta(() =>
        {
            Shown((f, p) => { f.Bounds = Moved; f.WindowState = FormWindowState.Maximized; });
            for (int i = 0; i < 2; i++)
                Shown((f, p) =>
                {
                    Assert.Equal(FormWindowState.Maximized, f.WindowState);
                    Assert.Equal(Moved, f.RestoreBounds);
                });
            Shown((f, p) => { f.WindowState = FormWindowState.Normal; Assert.Equal(Moved, f.Bounds); });
        });

        [Fact]
        public void A_missing_monitor_does_not_lose_the_position() => Sta(() =>
        {
            const string away = "Left: 90000\nTop: 100\nWidth: 620\nHeight: 440\n";
            File.WriteAllText(WindowPlacement.FileName, away);
            Shown((f, p) => Assert.Equal(WindowPlacement.Centered(new Size(620, 440), Area), f.Bounds));
            Assert.Equal(away, File.ReadAllText(WindowPlacement.FileName));      // the monitor may come back
            Shown((f, p) => f.Bounds = Moved);
            Shown((f, p) => Assert.Equal(Moved, f.Bounds));
        });

        [Theory]
        [InlineData(FormWindowState.Normal)]
        [InlineData(FormWindowState.Minimized)]
        [InlineData(FormWindowState.Maximized)]
        public void Reset_on_the_system_menu_brings_it_back_from_any_state(FormWindowState state) => Sta(() =>
        {
            Shown((f, p) =>
            {
                f.Bounds = new Rectangle(90000, 90000, 620, 440);
                p.Save();
                f.WindowState = state;
                SendMessage(f.Handle, 0x0112, (IntPtr)WindowPlacement.ResetCommand, IntPtr.Zero);
                Assert.Equal(FormWindowState.Normal, f.WindowState);
                Assert.Equal(Default, f.Bounds);
            });
            Assert.False(File.Exists(WindowPlacement.FileName));
            Shown((f, p) => Assert.Equal(Default, f.Bounds));
        });

        [Fact]
        public void A_broken_file_is_reported_and_ignored() => Sta(() =>
        {
            File.WriteAllText(WindowPlacement.FileName, "Left: here\n");
            string error = null;
            using (var form = new Form { Size = new Size(500, 400), ShowInTaskbar = false, Opacity = 0 })
            {
                new WindowPlacement(form, m => error = m);
                form.Show();
                Assert.Equal(Default, form.Bounds);
            }
            Assert.Contains(WindowPlacement.FileName, error);
        });

        [Fact]
        public void The_app_uses_it_and_has_a_reset_button() => VoltageCurveUITests.WithForm(form =>
        {
            Assert.NotNull(R.Get<WindowPlacement>(form, "_placement"));
            Assert.NotNull(R.Get<Button>(form, "btnResetWindow"));
        });

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    }
}
