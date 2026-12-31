using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// The Test buttons of the I/O Mappings editors stop when another page is opened, also while they are still connecting.
    /// Uses the real Form1, never shown, and tests that open nothing.
    /// </summary>
    public class EditorTestStopTests
    {
        public static IEnumerable<object[]> Tests => new[]
        {
            "_outputTest", "_inputTest", "_multiTest", "_voltagePreview", "_linkTest", "_encoderTest", "_dcTest", "_dcPosTest", "_bldcTest", "_servoTest", "_voTest",
        }.Select(t => new object[] { t });

        // Opens the I/O Mappings page (taken out of the form, which is not shown, so it counts as visible)
        private static Panel OpenPage(Form1 form)
        {
            var page = R.Get<Panel>(form, "pnlPageDevices");
            page.Parent = null;
            page.Visible = true;
            return page;
        }

        [Theory, MemberData(nameof(Tests))]
        public void Leaving_the_page_stops_the_test(string field) => VoltageCurveUITests.WithForm(form =>
        {
            var page = OpenPage(form);
            var test = R.Get<LiveTest>(form, field);
            bool undone = false;
            _ = test.StartAsync(undo => { undo(() => undone = true); return Task.CompletedTask; });
            Assert.True(test.Running);

            page.Visible = false;
            Assert.False(test.Running);
            Assert.True(undone);
        });

        [Theory, MemberData(nameof(Tests))]
        public void One_that_is_still_connecting_is_cancelled(string field) => VoltageCurveUITests.WithForm(form =>
        {
            var page = OpenPage(form);
            var test = R.Get<LiveTest>(form, field);
            _ = test.StartAsync(undo => new TaskCompletionSource<bool>().Task);
            Assert.True(test.Busy);

            page.Visible = false;
            Assert.True(test.Cancelled);
        });

        [Theory]
        [Trait("Category", "Regression")]
        [InlineData(0.0625, null, 0.0625)]     // only something else was changed
        [InlineData(0.00005, null, 0.00005)]
        [InlineData(0.0625, 0.0125, 0.0125)]   // four decimals can be typed
        public void Saving_an_encoder_keeps_its_exact_speed(double saved, double? typed, double expected) => VoltageCurveUITests.WithForm(form =>
        {
            var repo = R.Get<ConfigRepository>(form, "_config");
            var cfg = repo.Load() ?? new Config();
            cfg.PhidgetsEncoderInstances = new List<PhidgetsEncoderInst>
                { new PhidgetsEncoderInst { Serial = 1, HubPort = 0, Channel = 0, ProsimDataRef = "E_OLD", ScaleFactor = saved } };
            R.Call(form, "WriteConfig", cfg);

            R.Set(form, "_activeDeviceCategory", "Encoders");
            R.Call(form, "LoadDeviceListForCategory", "Encoders");
            R.Get<DeviceGridList>(form, "lstDevices").SelectedIndex = 0;
            if (typed.HasValue) R.Get<SettingSlider>(form, "sldEncoderSpeed").Value = typed.Value;
            R.Call(form, "SaveDeviceToConfig", 1, 0, 0, "E_NEW");

            var enc = Assert.Single(repo.Load().PhidgetsEncoderInstances);
            Assert.Equal("E_NEW", enc.ProsimDataRef);
            Assert.Equal(expected, enc.ScaleFactor);
        });

        // ── Device work: one piece after the other, off the UI thread ─────────────

        private static Task Queue(Form1 form, System.Action work) => (Task)R.Call(form, "QueueDeviceWork", "testing", work);

        [Fact]
        public void Device_work_runs_in_order_and_a_failure_does_not_stop_the_next() => VoltageCurveUITests.WithForm(form =>
        {
            var done = new List<int>();
            int ui = System.Threading.Thread.CurrentThread.ManagedThreadId, ranOn = ui;
            Queue(form, () => { System.Threading.Thread.Sleep(100); ranOn = System.Threading.Thread.CurrentThread.ManagedThreadId; done.Add(1); });
            Queue(form, () => throw new System.InvalidOperationException("test"));
            Assert.True(Queue(form, () => done.Add(2)).Wait(5000));
            Assert.Equal(new[] { 1, 2 }, done);
            Assert.NotEqual(ui, ranOn);
        });

        [Fact]
        [Trait("Category", "Regression")]
        public void Closing_the_app_during_an_encoder_test_does_not_open_the_borrowed_encoder_again() => VoltageCurveUITests.WithForm(form =>
        {
            bool reopened = false;
            var test = R.Get<LiveTest>(form, "_encoderTest");
            _ = test.StartAsync(undo => { undo(() => Queue(form, () => reopened = true)); return Task.CompletedTask; });

            R.Call(form, "OnFormClosing", new FormClosingEventArgs(CloseReason.UserClosing, false));

            Assert.False(test.Running);
            Assert.True(R.Get<Task>(form, "_deviceWork").Wait(5000));
            Assert.False(reopened);
        });
    }
}
