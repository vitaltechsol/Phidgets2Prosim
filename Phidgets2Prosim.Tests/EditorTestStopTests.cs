using System.Windows.Forms;
using Phidget22;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// The Test buttons of the I/O Mappings editors stop when another page is opened, also while they are still connecting.
    /// Uses the real Form1, never shown, and channels that are never opened.
    /// </summary>
    public class EditorTestStopTests
    {
        // Opens the I/O Mappings page (taken out of the form, which is not shown, so it counts as visible) and hides it again
        private static void LeavePage(Form1 form, string startedField, object started)
        {
            var page = R.Get<Panel>(form, "pnlPageDevices");
            page.Parent = null;
            page.Visible = true;
            R.Set(form, startedField, started);
            page.Visible = false;
        }

        [Fact]
        public void Output() => VoltageCurveUITests.WithForm(form =>
        {
            LeavePage(form, "_outputTest", new DigitalOutput());
            Assert.Null(R.Get<DigitalOutput>(form, "_outputTest"));
        });

        [Fact]
        public void Input() => VoltageCurveUITests.WithForm(form =>
        {
            LeavePage(form, "_inputTestRunning", true);
            Assert.False(R.Get<bool>(form, "_inputTestRunning"));
        });

        [Fact]
        public void Multi_input() => VoltageCurveUITests.WithForm(form =>
        {
            LeavePage(form, "_testRunning", true);
            Assert.False(R.Get<bool>(form, "_testRunning"));
        });

        [Fact]
        public void Voltage_input_preview() => VoltageCurveUITests.WithForm(form =>
        {
            LeavePage(form, "_previewRatio", new VoltageRatioInput());
            Assert.Null(R.Get<VoltageRatioInput>(form, "_previewRatio"));
        });

        [Fact]
        public void Link() => VoltageCurveUITests.WithForm(form =>
        {
            LeavePage(form, "_linkTest", PhidgetsLink.For(new PhidgetsLinkInst(), new Config()));
            Assert.Null(R.Get<PhidgetsLink>(form, "_linkTest"));
        });

        [Theory]
        [InlineData("_outputTestStarting", "_outputTestCancelled")]
        [InlineData("_linkTestStarting", "_linkTestCancelled")]
        [InlineData("_previewStarting", "_previewCancelled")]
        public void One_that_is_still_connecting_is_cancelled(string starting, string cancelled) => VoltageCurveUITests.WithForm(form =>
        {
            LeavePage(form, starting, true);
            Assert.True(R.Get<bool>(form, cancelled));
        });
    }
}
