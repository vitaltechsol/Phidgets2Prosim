using System.Drawing;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>One look for every "Test" button in the editors: green to start, red to stop.</summary>
    internal static class TestButtonStyle
    {
        public static readonly Size ButtonSize = new Size(100, 28);

        public static void Apply(ModernButton b, string startText = "Test")
        {
            b.Size = ButtonSize;
            SetRunning(b, false, startText);
        }

        public static void SetRunning(ModernButton b, bool running, string startText = "Test")
        {
            b.Text = running ? "■  Stop" : "▶  " + startText;
            b.Kind = running ? ButtonKind.DangerSolid : ButtonKind.Success;
        }
    }
}
