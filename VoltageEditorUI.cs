using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    // Voltage Out / Voltage In editor fields (shared panel, rows shown per category)
    public partial class Form1
    {
        private sealed class VoltageInputFields
        {
            public bool UseRange;
            public List<double> InputPoints, OutputPoints;
            public InterpolationMode Mode;
            public double MinChange, CurvePower;
            public int Interval;
        }

        private static void SetNud(NumericUpDown nud, double value)
        {
            decimal v = (decimal)value;
            nud.Value = Math.Max(nud.Minimum, Math.Min(nud.Maximum, v));
        }

        private static string JoinPoints(IEnumerable<double> pts) =>
            string.Join(",", (pts ?? new List<double>()).Select(d => d.ToString(CultureInfo.InvariantCulture)));

        private static bool TryParsePoints(string text, out List<double> result)
        {
            result = new List<double>();
            foreach (var part in text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return false;
                result.Add(d);
            }
            return true;
        }

        // Voltage In and Voltage Out share one grid: show only the rows of the active category (rows close up by themselves).
        // A Voltage Out set to Variable is written by a Link as plain volts (scale + offset): no SIN/COS, no smoothing timer.
        private void ReflowVoltageFields(bool isOutput, bool variable)
        {
            foreach (var c in new Control[] { txtVoltageMinChange, txtVoltageMax, chkVoltageUseRange, cboVoltageInterpolation, curveEditor,
                                              sectionVoltagePreview, btnVoltagePreview, lblVoltagePreviewStatus })
                gridVoltage.SetVisible(c, !isOutput);
            // the power exponent only applies to Curve mode
            gridVoltage.SetVisible(txtVoltageCurvePower, !isOutput && cboVoltageInterpolation.Text == "Curve");

            gridVoltage.SetVisible(txtVoltageScale, isOutput);
            gridVoltage.SetVisible(txtVoltageOffset, isOutput);
            foreach (var c in new Control[] { txtVoltageAmplitude, chkVoltageWrap360, chkVoltageUseSinCos })
                gridVoltage.SetVisible(c, isOutput && !variable);
            gridVoltage.SetVisible(txtVoltageInterval, !(isOutput && variable));
        }

        private bool _voltageMaxLoading;

        // Sets the Max Output field and the curve axis without rescaling the points (used when loading)
        private void SetVoltageMax(double max)
        {
            _voltageMaxLoading = true;
            try
            {
                decimal v = Math.Max(txtVoltageMax.Minimum, Math.Min(txtVoltageMax.Maximum, (decimal)Math.Ceiling(max)));
                txtVoltageMax.Value = v;
                if (curveEditor != null) curveEditor.OutputMax = (double)v;
            }
            finally { _voltageMaxLoading = false; }
        }

        private void ResetVoltageFields()
        {
            chkVoltageUseSinCos.Checked = false;
            chkVoltageUseRange.Checked = false;
            chkVoltageWrap360.Checked = false;
            SetVoltageMax(255);
            SetVoltagePoints("0,1", "0,255");
            cboVoltageInterpolation.Text = "Linear";
            txtVoltageMinChange.Value = 0.002M;
            txtVoltageInterval.Value = 50M;
            txtVoltageCurvePower.Value = 2.0M;
            txtVoltageScale.Value = 500M;
            txtVoltageOffset.Value = 0M;
            txtVoltageAmplitude.Value = 10M;
        }

        // ── Voltage Out ───────────────────────────────────────────────────────────
        private void LoadVoltageOutputFields(PhidgetsVoltageOutputInst v)
        {
            SetNud(txtVoltageScale, v.ScaleFactor);
            SetNud(txtVoltageOffset, v.Offset);
            SetNud(txtVoltageInterval, v.Interval);
            SetNud(txtVoltageAmplitude, v.AmplitudeVolts);
            chkVoltageUseSinCos.Checked = v.UseSinCos;
            chkVoltageWrap360.Checked = v.WrapDegrees360;
        }

        private void ReadVoltageOutputFields(PhidgetsVoltageOutputInst v)
        {
            v.ScaleFactor = (double)txtVoltageScale.Value;
            v.Offset = (double)txtVoltageOffset.Value;
            v.Interval = (int)txtVoltageInterval.Value;
            v.AmplitudeVolts = (double)txtVoltageAmplitude.Value;
            v.UseSinCos = chkVoltageUseSinCos.Checked;
            v.WrapDegrees360 = chkVoltageWrap360.Checked;
        }

        // Sets both point boxes, then updates the curve once. One at a time, the curve saw the new input points with the
        // previous output points (e.g. the reset's 0..255), raised Max output to fit them, and never lowered it again.
        private void SetVoltagePoints(string inputs, string outputs)
        {
            _curveSync = true;
            try
            {
                txtVoltageInputPoints.Text = inputs;
                txtVoltageOutputPoints.Text = outputs;
            }
            finally { _curveSync = false; }
            if (curveEditor != null) ApplyPointsTextToEditor();
        }

        // ── Voltage In ────────────────────────────────────────────────────────────
        private void LoadVoltageInputFields(PhidgetsVoltageInputInst vi)
        {
            chkVoltageUseRange.Checked = vi.UseRange;
            // the max is the last output point (255 when unset); set it first so the curve axis fits the points
            var outs = vi.OutputPoints;
            SetVoltageMax(outs != null && outs.Count > 0 ? outs.Max() : 255);
            SetVoltagePoints(JoinPoints(vi.InputPoints), JoinPoints(vi.OutputPoints));
            cboVoltageInterpolation.Text = vi.InterpolationMode.ToString();
            SetNud(txtVoltageMinChange, vi.MinChangeTriggerValue);
            SetNud(txtVoltageInterval, vi.DataInterval);
            SetNud(txtVoltageCurvePower, vi.CurvePower);
        }

        private bool TryParseVoltageInputFields(out VoltageInputFields f)
        {
            f = null;
            if (!TryParsePoints(txtVoltageInputPoints.Text, out var inPts) || !TryParsePoints(txtVoltageOutputPoints.Text, out var outPts)
                || inPts.Count < 2 || inPts.Count != outPts.Count)
            {
                MessageBox.Show("Input points and output points must be comma-separated numbers, at least 2, with the same count.",
                    "Voltage Input", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            if (!Enum.TryParse(cboVoltageInterpolation.Text, true, out InterpolationMode mode)) mode = InterpolationMode.Linear;

            f = new VoltageInputFields
            {
                UseRange = chkVoltageUseRange.Checked,
                InputPoints = inPts,
                OutputPoints = outPts,
                Mode = mode,
                MinChange = (double)txtVoltageMinChange.Value,
                CurvePower = (double)txtVoltageCurvePower.Value,
                Interval = (int)txtVoltageInterval.Value,
            };
            return true;
        }

        private static void ApplyVoltageInputFields(PhidgetsVoltageInputInst vi, VoltageInputFields f)
        {
            vi.UseRange = f.UseRange;
            vi.InputPoints = f.InputPoints;
            vi.OutputPoints = f.OutputPoints;
            vi.InterpolationMode = f.Mode;
            vi.MinChangeTriggerValue = f.MinChange;
            vi.CurvePower = f.CurvePower;
            vi.DataInterval = f.Interval;
        }
    }
}
