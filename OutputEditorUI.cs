using System;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    // Outputs / Gates / Audio editor fields (one shared panel; the fields shown depend on the category)
    public partial class Form1
    {
        private static bool IsOutputCategory(string category) =>
            category == "Outputs" || category == "Gates" || category == "Audio";

        // ── Reset ────────────────────────────────────────────────────────────────

        private void ResetOutputFields()
        {
            txtOutputRefOff.Text = ""; txtOutputRef2.Text = ""; txtOutputFreq.Text = ""; cboGateOperator.Text = "OR";
            chkOutputInverse.Checked = false; txtOutputDelayOn.Value = 0; txtOutputMaxTimeOn.Value = 0;
            txtValueOn.Value = 1; txtValueOff.Value = 0; txtValueDim.Value = 0.7M;
        }

        // ── Load into the editor ─────────────────────────────────────────────────

        private void LoadOutputFields(PhidgetsOutputInst o)
        {
            txtOutputRefOff.Text  = o.ProsimDataRefOff ?? "";
            txtOutputRef2.Text    = ""; // ProsimDataRef2 is not on PhidgetsOutputInst
            txtOutputFreq.Text    = o.Frequency?.ToString(CultureInfo.InvariantCulture) ?? "";
            chkOutputInverse.Checked = o.Inverse == true;
            SetNud(txtOutputDelayOn, o.DelayOn ?? 0);
            SetNud(txtOutputMaxTimeOn, o.MaxTimeOn ?? 0);
            txtValueOn.Value  = ClampToRange((decimal)o.ValueOn, txtValueOn.Minimum, txtValueOn.Maximum);
            txtValueOff.Value = ClampToRange((decimal)o.ValueOff, txtValueOff.Minimum, txtValueOff.Maximum);
            txtValueDim.Value = ClampToRange((decimal)o.ValueDim, txtValueDim.Minimum, txtValueDim.Maximum);
        }

        private void LoadGateFields(PhidgetsGateInst g)
        {
            txtOutputRefOff.Text = g.ProsimDataRefOff ?? "";
            txtOutputRef2.Text   = g.ProsimDataRef2 ?? "";
            cboGateOperator.Text = string.Equals(g.Operator, "AND", StringComparison.OrdinalIgnoreCase) ? "AND" : "OR";
            chkOutputInverse.Checked = g.Inverse;
            SetNud(txtOutputDelayOn, g.DelayOn ?? 0);
            SetNud(txtOutputMaxTimeOn, g.MaxTimeOn ?? 0);
        }

        private void LoadAudioFields(PhidgetsAudioInst a)
        {
            txtOutputRefOff.Text = a.ProsimDataRefOff ?? "";
            chkOutputInverse.Checked = a.Inverse == true;
            SetNud(txtOutputDelayOn, a.DelayOn ?? 0);
            SetNud(txtOutputMaxTimeOn, a.MaxTimeOn ?? 0);
        }

        // ── Read from the editor ─────────────────────────────────────────────────

        private int? OutputDelayOn()   => txtOutputDelayOn.Value   > 0 ? (int?)((int)txtOutputDelayOn.Value)   : null;
        private int? OutputMaxTimeOn() => txtOutputMaxTimeOn.Value > 0 ? (int?)((int)txtOutputMaxTimeOn.Value) : null;

        // The PWM frequency field: empty, or a positive number of Hz (false, with a message, otherwise)
        private bool TryReadOutputFrequency(out double? hz)
        {
            hz = null;
            string text = txtOutputFreq.Text.Trim();
            if (text == "") return true;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0) { hz = v; return true; }
            MessageBox.Show("Frequency must be a positive number of Hz, or empty.", "Output", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            txtOutputFreq.Focus();
            return false;
        }

        // `frequency` comes from TryReadOutputFrequency (called first, so a bad value is caught before anything changes)
        private void ReadOutputFields(PhidgetsOutputInst o, double? frequency)
        {
            o.ProsimDataRefOff = VariableSource ? null : txtOutputRefOff.Text.NullIfEmpty();
            o.UserVariable     = VariableName();
            o.Frequency        = frequency;
            o.Inverse          = chkOutputInverse.Checked ? (bool?)true : null;
            o.DelayOn          = OutputDelayOn();
            o.MaxTimeOn        = OutputMaxTimeOn();
            o.ValueOn  = (double)txtValueOn.Value;
            o.ValueOff = (double)txtValueOff.Value;
            o.ValueDim = (double)txtValueDim.Value;
        }

        private void ReadGateFields(PhidgetsGateInst g)
        {
            g.ProsimDataRefOff = txtOutputRefOff.Text.NullIfEmpty();
            g.ProsimDataRef2   = txtOutputRef2.Text.NullIfEmpty();
            g.Operator         = g.ProsimDataRef2 != null && cboGateOperator.Text == "AND" ? "AND" : "OR";
            g.Inverse          = chkOutputInverse.Checked;
            g.DelayOn          = OutputDelayOn();
            g.MaxTimeOn        = OutputMaxTimeOn();
        }

        private void ReadAudioFields(PhidgetsAudioInst a)
        {
            a.ProsimDataRefOff = txtOutputRefOff.Text.NullIfEmpty();
            a.Inverse          = chkOutputInverse.Checked ? (bool?)true : null;
            a.DelayOn          = OutputDelayOn();
            a.MaxTimeOn        = OutputMaxTimeOn();
        }

        // ── Layout ───────────────────────────────────────────────────────────────

        // Outputs and Gates share one panel; show only the fields each type actually supports (rows close up by themselves).
        // Audio has no variable, no on/off/dim brightness and no frequency (they are not read or saved for it).
        // An Output set to Variable has no DataRefs or timing: on / off / invert / frequency are what a Link (or the variable) uses.
        private void ApplyOutputFieldVisibility(bool gate, bool audio, bool variable)
        {
            bool plainOutput = !gate && !audio;
            sectionOutputRefs.Visible = !variable;
            gridOutputs.SetVisible(txtOutputRefOff, !variable);
            gridOutputs.SetVisible(txtOutputDelayOn, !variable);
            gridOutputs.SetVisible(txtOutputMaxTimeOn, !variable);
            sectionOutputBrightness.Visible = plainOutput;
            gridOutputs.SetVisible(txtValueOn, plainOutput);
            gridOutputs.SetVisible(txtValueOff, plainOutput);
            gridOutputs.SetVisible(txtValueDim, plainOutput && !variable);
            gridOutputs.SetVisible(txtOutputFreq, plainOutput);
            gridOutputs.SetVisible(cboGateOperator, gate);
            gridOutputs.SetVisible(txtOutputRef2, gate);
        }
    }
}
