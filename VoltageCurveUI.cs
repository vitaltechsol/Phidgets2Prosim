using System;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    // Hosts the curve editor in the Voltage In panel. The (hidden) point text boxes stay the source of truth
    // for load/save, so the editor and the config code stay in sync through them.
    public partial class Form1
    {
        private VoltageCurveEditor curveEditor;
        private bool _curveSync;

        private void InitializeVoltageCurveEditor()
        {
            curveEditor = new VoltageCurveEditor { Size = new System.Drawing.Size(385, 270) };
            gridVoltage.AddFull(curveEditor, 6);

            curveEditor.PointsChanged += (s, e) =>
            {
                _curveSync = true;
                try
                {
                    txtVoltageInputPoints.Text = JoinPoints(curveEditor.InputPoints);
                    txtVoltageOutputPoints.Text = JoinPoints(curveEditor.OutputPoints);
                }
                finally { _curveSync = false; }
                RefreshVoltagePreview();
            };
            EventHandler fromText = (s, e) => { if (!_curveSync) ApplyPointsTextToEditor(); };
            txtVoltageInputPoints.TextChanged += fromText;
            txtVoltageOutputPoints.TextChanged += fromText;

            // Max Output field: rescales the curve; a loaded/typed point above the max raises the field
            txtVoltageMax.ValueChanged += (s, e) =>
            {
                if (_voltageMaxLoading) return;
                curveEditor.ScaleOutputMax((double)txtVoltageMax.Value);
            };
            curveEditor.OutputMaxRaised += (s, e) =>
            {
                _voltageMaxLoading = true;
                try { txtVoltageMax.Value = Math.Max(txtVoltageMax.Minimum, Math.Min(txtVoltageMax.Maximum, (decimal)curveEditor.OutputMax)); }
                finally { _voltageMaxLoading = false; }
            };

            // not TextChanged: a drop-down list does not raise it when the user picks an item
            cboVoltageInterpolation.SelectedIndexChanged += (s, e) => ApplyCurveSettings();
            txtVoltageCurvePower.ValueChanged += (s, e) => ApplyCurveSettings();
            chkVoltageUseRange.CheckedChanged += (s, e) => ApplyCurveSettings();

            ApplyCurveSettings();
            ApplyPointsTextToEditor();
        }

        private void ApplyPointsTextToEditor()
        {
            if (TryParsePoints(txtVoltageInputPoints.Text, out var xs) && TryParsePoints(txtVoltageOutputPoints.Text, out var ys)
                && xs.Count >= 2 && xs.Count == ys.Count)
                curveEditor.SetPoints(xs, ys);
        }

        private void ApplyCurveSettings()
        {
            if (!Enum.TryParse(cboVoltageInterpolation.Text, true, out InterpolationMode mode)) mode = InterpolationMode.Linear;
            curveEditor.Mode = mode;
            // Power exponent is only relevant (and only shown) in Curve mode
            bool curve = mode == InterpolationMode.Curve && pnlAdvancedProperties_Voltages.Visible && _activeDeviceCategory != "Voltage Out";
            gridVoltage.SetVisible(txtVoltageCurvePower, curve);
            curveEditor.CurvePower = (double)txtVoltageCurvePower.Value;
            curveEditor.AxisMax = chkVoltageUseRange.Checked ? 5 : 1;
        }
    }
}
