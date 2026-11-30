using System.Drawing;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>One look for every "Test" button in the editors: small, flat, green to start / red to stop.</summary>
    internal static class TestButtonStyle
    {
        public static readonly Size ButtonSize = new Size(100, 26);
        private static readonly Color Idle = Color.FromArgb(16, 185, 129);
        private static readonly Color Running = Color.FromArgb(239, 68, 68);

        public static void Apply(Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.Size = ButtonSize;
            b.ForeColor = Color.White;
            b.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
            b.Cursor = Cursors.Hand;
            SetRunning(b, false);
        }

        public static void SetRunning(Button b, bool running)
        {
            b.Text = running ? "■  Stop" : "▶  Test";
            b.BackColor = running ? Running : Idle;
        }
    }
}
