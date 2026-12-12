namespace Phidgets2Prosim
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Linq;
    using System.Windows.Forms;

    // Sidebar "ProSim Shortcuts": one small button per configured Button mapping (I/O Mappings > Buttons). Holding it
    // down writes its On value to its ProSim ref, letting go writes its Off value (1 / 0 unless set in the editor);
    // those are enabled only while ProSim is connected. A Button set to a Link switch instead holds that switch on while
    // pressed (HeldSwitches), so its Links work as if the switch were on; it needs no ProSim.
    public partial class Form1
    {
        private Label _lblShortcuts;
        private FlowLayoutPanel _flowShortcuts;
        private readonly List<PhidgetsButton> _shortcutWriters = new List<PhidgetsButton>();

        private void InitShortcutsSidebar()
        {
            int top = btnNavSettings.Bottom + 18;
            _lblShortcuts = new Label
            {
                Text = "PROSIM SHORTCUTS", Font = new Font("Segoe UI Semibold", 7F), ForeColor = Theme.SidebarText,
                AutoSize = true, Location = new Point(19, top), BackColor = Color.Transparent, UseMnemonic = false, Visible = false,
            };
            _flowShortcuts = new FlowLayoutPanel
            {
                Location = new Point(18, top + 20), Width = pnlSidebar.Width - 24, BackColor = Theme.Sidebar,
                FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoScroll = true,
                Padding = new Padding(0), Margin = new Padding(0), Visible = false,
            };
            pnlSidebar.Controls.Add(_lblShortcuts);
            pnlSidebar.Controls.Add(_flowShortcuts);
            pnlSidebar.Resize += (s, e) => SizeShortcutsPanel();
            SizeShortcutsPanel();
        }

        // Fills the space down to the status lines docked at the bottom of the sidebar (scrolls when there are many)
        private void SizeShortcutsPanel()
        {
            if (_flowShortcuts == null) return;
            int bottom = pnlSidebar.ClientSize.Height - lblSidebarStatus.Height - lblSidebarVersion.Height - 8;
            _flowShortcuts.Height = Math.Max(0, bottom - _flowShortcuts.Top);
        }

        /// <summary>Rebuilds the shortcut buttons from the Buttons section of config.yaml (UI thread).</summary>
        private void RefreshShortcuts()
        {
            if (_flowShortcuts == null) return;
            List<PhidgetsButtonInst> insts;
            try { insts = _config.Load()?.PhidgetsButtonInstances ?? new List<PhidgetsButtonInst>(); }
            catch (Exception ex) { DisplayErrorLog("Could not load ProSim shortcuts: " + ex.Message); return; }

            _flowShortcuts.SuspendLayout();
            foreach (Control c in _flowShortcuts.Controls.Cast<Control>().ToList()) c.Dispose();
            _flowShortcuts.Controls.Clear();
            foreach (var w in _shortcutWriters) w.Release();
            _shortcutWriters.Clear();

            int maxWidth = _flowShortcuts.ClientSize.Width - SystemInformation.VerticalScrollBarWidth;
            foreach (var inst in insts.Where(i => i != null))
            {
                if (LinkNames.IsVariableMode(inst))
                {
                    // a Link switch: held on while pressed
                    string sw = inst.UserVariable.Trim();
                    string label = string.IsNullOrWhiteSpace(inst.Name) ? sw : inst.Name.Trim();
                    _flowShortcuts.Controls.Add(NewShortcutButton(label, $"Hold to turn on the switch '{sw}' for its Links",
                        () => HeldSwitches.Hold(sw), () => HeldSwitches.LetGo(sw), needsProsim: false, maxWidth));
                    continue;
                }
                if (string.IsNullOrWhiteSpace(inst.ProsimDataRef)) continue;
                string fullRef = PhidgetsButton.FullRef(inst.ProsimDataRef);
                string text = string.IsNullOrWhiteSpace(inst.Name) ? inst.ProsimDataRef.Trim() : inst.Name.Trim();
                var writer = new PhidgetsButton(_shortcutWriters.Count, text, _prosim.Connection, fullRef, inst.InputValue, inst.OffInputValue);
                writer.ErrorLog += DisplayErrorLog;
                writer.InfoLog  += DisplayInfoLog;
                _shortcutWriters.Add(writer);
                _flowShortcuts.Controls.Add(NewShortcutButton(text, $"Hold to send {inst.InputValue} to {fullRef} ({inst.OffInputValue} when released)",
                    () => writer.StateChangeOn(null, EventArgs.Empty), () => writer.StateChangeOff(null, EventArgs.Empty), needsProsim: true, maxWidth));
            }
            _flowShortcuts.ResumeLayout();

            bool any = _flowShortcuts.Controls.Count > 0;
            _lblShortcuts.Visible = _flowShortcuts.Visible = any;
            UpdateShortcutsEnabled();
        }

        // A momentary button: on() when pressed, off() when let go (also when the press ends some other way). Tag: needs ProSim.
        private ModernButton NewShortcutButton(string text, string tip, Action on, Action off, bool needsProsim, int maxWidth)
        {
            int w = TextRenderer.MeasureText(text, Theme.Small, new Size(int.MaxValue, 24), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
            var b = new ModernButton
            {
                Kind = ButtonKind.Shortcut, Text = text, Font = Theme.Small, Padding = new Padding(4, 0, 4, 0),
                Size = new Size(Math.Min(maxWidth, Math.Max(40, w + 20)), 24), Margin = new Padding(0, 0, 6, 6),
                TabStop = false, Tag = needsProsim,
            };
            _tips.SetToolTip(b, tip);

            bool down = false;
            void Press()   { if (down) return; down = true;  on(); }
            void Release() { if (!down) return; down = false; off(); }

            b.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) Press(); };
            b.MouseUp   += (s, e) => { if (e.Button == MouseButtons.Left) Release(); };
            b.MouseCaptureChanged += (s, e) => Release();   // the press ended some other way (window lost focus, ...)
            b.EnabledChanged      += (s, e) => Release();   // ProSim went away while held
            b.Disposed            += (s, e) => Release();
            return b;
        }

        // Writing a ref needs ProSim: those shortcuts are greyed out while it is not connected (Link switches work anyway)
        private void UpdateShortcutsEnabled()
        {
            if (_flowShortcuts == null) return;
            bool on = _prosim.IsConnected;
            foreach (Control c in _flowShortcuts.Controls) c.Enabled = on || !(c.Tag is bool needsProsim && needsProsim);
        }
    }
}
