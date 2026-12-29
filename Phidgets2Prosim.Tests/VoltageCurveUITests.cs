using System;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>Voltage In editor: the curve graph follows the Interpolation drop-down. Uses the real Form1, never shown (so it opens no hardware).</summary>
    public class VoltageCurveUITests
    {
        private const int CB_SETCURSEL = 0x014E, WM_COMMAND = 0x0111, CBN_SELCHANGE = 1;

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        // Picks an item the way a user does. Setting Text or SelectedIndex from code raises other events
        // (Text also raises TextChanged), which would hide a handler that never runs for a real pick.
        private static void UserPicks(ComboBox combo, string item)
        {
            int index = combo.Items.IndexOf(item);
            Assert.True(index >= 0, item + " is not in the list");
            SendMessage(combo.Handle, CB_SETCURSEL, (IntPtr)index, IntPtr.Zero);
            SendMessage(combo.Parent.Handle, WM_COMMAND, (IntPtr)(CBN_SELCHANGE << 16), combo.Handle);
            Assert.Equal(item, combo.Text);
        }

        private static void WithForm(Action<ComboBox, VoltageCurveEditor> test) => WithForm(form =>
            test(R.Get<ComboBox>(form, "cboVoltageInterpolation"), R.Get<VoltageCurveEditor>(form, "curveEditor")));

        internal static void WithForm(Action<Form1> test)
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using (new TempWorkDir())      // Form1 creates config.yaml in the current directory
                    using (var form = new Form1())
                        test(form);
                }
                catch (Exception ex) { error = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
        }

        [Fact]
        public void Picking_an_interpolation_updates_the_graph() => WithForm((combo, graph) =>
        {
            Assert.Equal(InterpolationMode.Linear, graph.Mode);
            foreach (var mode in new[] { InterpolationMode.Curve, InterpolationMode.Spline, InterpolationMode.Linear })
            {
                UserPicks(combo, mode.ToString());
                Assert.Equal(mode, graph.Mode);
            }
        });

        [Fact]
        public void Loading_a_saved_interpolation_updates_the_graph() => WithForm((combo, graph) =>
        {
            combo.Text = "Spline";   // how LoadVoltageInputFields fills the editor
            Assert.Equal(InterpolationMode.Spline, graph.Mode);
        });

        [Fact]
        public void Power_arrows_move_the_curve_in_small_steps_and_never_reach_zero() => WithForm((Form1 form) =>
        {
            var power = R.Get<NumericUpDown>(form, "txtVoltageCurvePower");
            var graph = R.Get<VoltageCurveEditor>(form, "curveEditor");
            Assert.Equal(2.0, graph.CurvePower);

            power.UpButton();
            Assert.Equal(2.1, graph.CurvePower, 9);

            for (int i = 0; i < 50; i++) power.DownButton();
            Assert.Equal(0.1, graph.CurvePower, 9);   // a power of 0 would turn the curve into a jump
        });

        [Fact]
        public void Power_shows_two_decimals() => WithForm((Form1 form) =>
        {
            var power = R.Get<NumericUpDown>(form, "txtVoltageCurvePower");
            power.Value = 1.25M;
            Assert.Equal(1.25M.ToString("F2"), power.Text);
        });
    }
}
