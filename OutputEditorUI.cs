using System;
using System.Linq;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    // Outputs / Gates / Audio editor fields (one shared panel; the fields shown depend on the category)
    public partial class Form1
    {
        private Label lblUVar, lblOp, lblR2G, lblVOn, lblVOff, lblVDim;

        private static bool IsOutputCategory(string category) =>
            category == "Outputs" || category == "Gates" || category == "Audio";

        // ── Reset ────────────────────────────────────────────────────────────────

        private void ResetOutputFields()
        {
            txtOutputRefOff.Text = ""; txtOutputRef2.Text = ""; txtOutputUserVar.Text = ""; cboGateOperator.Text = "OR";
            chkOutputInverse.Checked = false; txtOutputDelayOn.Value = 0; txtOutputMaxTimeOn.Value = 0;
            txtValueOn.Value = 1; txtValueOff.Value = 0; txtValueDim.Value = 0.7M;
        }

        // ── Load into the editor ─────────────────────────────────────────────────

        private void LoadOutputFields(PhidgetsOutputInst o)
        {
            txtOutputRefOff.Text  = o.ProsimDataRefOff ?? "";
            txtOutputRef2.Text    = ""; // ProsimDataRef2 is not on PhidgetsOutputInst
            txtOutputUserVar.Text = o.UserVariable      ?? "";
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

        private void ReadOutputFields(PhidgetsOutputInst o)
        {
            o.ProsimDataRefOff = txtOutputRefOff.Text.NullIfEmpty();
            o.UserVariable     = txtOutputUserVar.Text.NullIfEmpty();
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

        // Outputs and Gates share one panel; show only the fields each type actually supports and close the gaps.
        // (Audio uses the Outputs layout.)
        private void ApplyOutputFieldVisibility(bool gate)
        {
            lblUVar.Visible = txtOutputUserVar.Visible = !gate;
            lblVOn.Visible = txtValueOn.Visible = lblVOff.Visible = txtValueOff.Visible = lblVDim.Visible = txtValueDim.Visible = !gate;
            lblOp.Visible = cboGateOperator.Visible = lblR2G.Visible = txtOutputRef2.Visible = gate;

            int y = 120; // first row after "Inactive Trigger Ref"
            void Row(Label lbl, params Control[] ctrls)
            {
                lbl.Top = y + 3;
                foreach (var c in ctrls) c.Top = y + 2;
                y += 30;
            }
            if (gate)
            {
                Row(lblR2G, txtOutputRef2);
                Row(lblOp, cboGateOperator);
            }
            else
            {
                Row(lblUVar, txtOutputUserVar);
                lblVOn.Top = y + 3; txtValueOn.Top = y + 2;
                lblVOff.Top = y + 3; txtValueOff.Top = y + 2;
                lblVDim.Top = y + 3; txtValueDim.Top = y + 2;
                y += 30;
            }
            if (btnOutputTest != null)
            {
                btnOutputTest.Top = y + 10;
                lblOutputTestStatus.Top = y + 46;
                pnlAdvancedProperties_Outputs.Controls.OfType<Label>().First(l => l.Text == "Test (not saved):").Top = y + 16;
            }
        }
    }
}
