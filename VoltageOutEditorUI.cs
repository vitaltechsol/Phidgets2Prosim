using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    // "Voltage Out" category of the I/O Mappings page (PhidgetsVoltageOutputInstances): gauges driven by a voltage.
    // Hub, port and DataRef (or variable name) come from the common form above.
    public partial class Form1
    {
        private const string VoltageOutCategory = DeviceCategories.VoltageOut;

        private Panel pnlAdvancedProperties_VoltageOut;
        private FormGrid gridVoltageOut;
        private ComboBox cboVoMode;
        private SettingSlider sldVoInterval, sldVoTestVolts, sldVoTestValue;
        private NumericUpDown nudVoScale, nudVoOffset, nudVoAmplitude, nudVoMin, nudVoMax, nudVoMaxGauge;
        private CheckBox chkVoWrap360, chkVoSinCos;
        private Control sectionVoScaling, sectionVoPoints;
        private GaugeScaleEditor voScale;
        private ModernButton btnVoSetPoint;
        private Label lblVoLive, lblVoPointsHint;
        private readonly Timer _voLiveTimer = new Timer { Interval = 100 };
        private bool _voLoading;

        // What the form shows for a new mapping
        private static PhidgetsVoltageOutputInst NewVoltageOut() => new PhidgetsVoltageOutputInst { ScaleFactor = 500, Interval = 50 };

        private Panel BuildVoltageOutEditor()
        {
            var host = NewEditorPanel();
            var grid = gridVoltageOut = new FormGrid(_tips);
            var def = NewVoltageOut();

            DcSection(grid, "Output", "How the gauge value becomes a voltage");
            cboVoMode = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cboVoMode.Items.AddRange(new object[] { "Scaling", "Points" });   // in the order of VoltageOutputMode
            cboVoMode.SelectedIndex = 0;
            DcRow(grid, "Mode", cboVoMode, "Scaling: volts = value ÷ scale factor + offset, for a gauge with an even scale. Points: set the volts for each mark on a graph.");
            // Phidgets gives no update interval for its voltage outputs: this is how often the app writes the next step
            sldVoInterval = new SettingSlider(10, 200, 1, def.Interval, 1, 10000);
            SliderRow(grid, "Interval (ms)", sldVoInterval, "Time between two steps of the needle. Each step is at most 0.1 V (SmoothFactor in config.yaml), so a shorter interval is smoother and faster.");

            sectionVoScaling = grid.Section("Scaling");
            nudVoScale = DcNumber(-1000000, 1000000, 4, (decimal)def.ScaleFactor);
            DcRow(grid, "Scale factor", nudVoScale, "The gauge value is divided by this to get volts: 0–5000 with 500 gives 0–10 V.");
            nudVoOffset = DcNumber(-1000, 1000, 2, 0);
            DcRow(grid, "Offset", nudVoOffset, "Added after the division: volts, or degrees with SIN/COS.");
            nudVoAmplitude = DcNumber(0, 100, 1, (decimal)def.AmplitudeVolts);
            DcRow(grid, "Amplitude (V)", nudVoAmplitude, "Peak voltage of the SIN/COS outputs.");
            grid.Break();
            chkVoWrap360 = new CheckBox { Text = "Wrap 360° (gauges)" };
            DcRow(grid, null, chkVoWrap360, "SIN/COS: the value is an angle that wraps at 360° and turns the short way.");
            chkVoSinCos = new CheckBox { Text = "SIN/COS vector outputs" };
            DcRow(grid, null, chkVoSinCos, "Drive two outputs with the sine and cosine of the value.");

            sectionVoPoints = grid.Section("Gauge scale");
            nudVoMin = DcNumber(-10, 10, 2, (decimal)def.MinVoltage);
            DcRow(grid, "Min voltage", nudVoMin, "The output never goes below this. Use −10 for a gauge that needs a negative voltage, on a ±10 V module.");
            nudVoMax = DcNumber(-10, 10, 2, (decimal)def.MaxVoltage);
            DcRow(grid, "Max voltage", nudVoMax, "The output never goes above this. Set it to what the gauge can take.");
            nudVoMaxGauge = DcNumber(0.01M, 1000000, 2, (decimal)def.MaxGaugeValue);
            DcRow(grid, "Max gauge value", nudVoMaxGauge, "The highest value ProSim sends for this gauge: where the graph ends. It follows a point set beyond it.");
            voScale = grid.AddFull(new GaugeScaleEditor("Volts", "No points yet. Click to add one.", valueIsPosition: false), 4);
            _tips.SetToolTip(voScale, "Gauge value across, volts up. Drag a point, click the line to add one, right-click to remove it.");
            voScale.PointsChanged += (s, e) => KeepPointsWithinMaxGauge();
            voScale.PositionPicked += v => { if (_voTestOut != null) sldVoTestVolts.Value = v; };

            grid.Section("Test (not saved)");
            sldVoTestVolts = new SettingSlider(def.MinVoltage, def.MaxVoltage, 0.01, 0, showReset: false);
            SliderRow(grid, "Test voltage", sldVoTestVolts, "The voltage put out while the test runs. Not saved by itself: Set point puts it in the graph.");
            sldVoTestValue = new SettingSlider(0, 5000, 1, 0, showReset: false);
            SliderRow(grid, "Test gauge value", sldVoTestValue, "Drives the gauge as if ProSim sent this value, with the scaling above. It covers the values that stay within ±10 V.");
            var button = new ModernButton();
            var status = new Label { Text = "Stopped", ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            grid.AddTestRow(button, status, "Starts/stops driving the gauge from the slider. The settings above apply live. It also stops when you switch mode, mapping or page.");
            _voTest = new LiveTest(button, status);
            _voTest.Refresh += ShowVoTestState;
            _voTest.StopWhenHidden(this, grid, pnlPageDevices);
            button.Click += async (s, e) => { if (_voTest.Running) _voTest.Stop(); else await StartVoTest(); };
            foreach (var slider in new[] { sldVoTestVolts, sldVoTestValue })
                slider.ValueChanged += (s, e) => { if (!_voLoading) MoveVoTest(); };

            btnVoSetPoint = new ModernButton { Text = "Set point", Kind = ButtonKind.Primary, Size = TestButtonStyle.ButtonSize, Enabled = false };
            lblVoLive = new Label { ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            grid.AddTestRow(btnVoSetPoint, lblVoLive, "The needle is right: the test voltage now belongs to the gauge value ProSim shows now.");
            btnVoSetPoint.Click += (s, e) => { var gauge = GaugeNow(VoGaugeName); if (gauge != null) voScale.SetPoint(gauge.Value, sldVoTestVolts.Value); };
            lblVoPointsHint = grid.AddHint("With ProSim connected: press Test, move the gauge in the simulator to a mark, change the voltage until the needle is on the same mark, and press Set point. Repeat for each mark, then Save.");
            _voLiveTimer.Tick += (s, e) => { if (host.Visible && pnlPageDevices.Visible && VoPoints) ShowVoGauge(); };
            _voLiveTimer.Start();
            host.Disposed += (s, e) => _voLiveTimer.Dispose();

            cboVoMode.SelectedIndexChanged += (s, e) =>
            {
                if (_voLoading) return;
                _voTest.Stop();
                PausePainting(pnlDeviceEditorCard, ShowVoltageOutRows);
                StartVoAtKnownMarks();
                VoSettingChanged();
            };
            txtDeviceProsimRef.TextChanged += (s, e) =>
            {
                if (_voLoading || _activeDeviceCategory != VoltageOutCategory) return;
                voScale.ForgetLive();   // what was seen of the old gauge is not the range of this one
                StartVoAtKnownMarks();
            };
            chkVoSinCos.CheckedChanged += (s, e) => { if (!_voLoading) _voTest.Stop(); VoSettingChanged(); };   // (it uses other channels)
            chkVoWrap360.CheckedChanged += (s, e) => VoSettingChanged();
            foreach (var n in new[] { nudVoScale, nudVoOffset, nudVoAmplitude, nudVoMin, nudVoMax }) n.ValueChanged += (s, e) => VoSettingChanged();
            sldVoInterval.ValueChanged += (s, e) => VoSettingChanged();
            nudVoMaxGauge.ValueChanged += (s, e) => { if (!_voLoading) KeepPointsWithinMaxGauge(); };

            host.Controls.Add(grid);
            pnlAdvancedProperties_VoltageOut = host;   // (shown / hidden by ShowEditorPanel)
            ShowVoltageOut(def);
            return host;
        }

        private bool VoPoints => cboVoMode.SelectedIndex == (int)VoltageOutputMode.Points;

        // The rows of the picked mode. Set to Variable, a Link writes the volts itself: no SIN/COS, no steps, and no ProSim gauge.
        private void ShowVoltageOutRows()
        {
            if (gridVoltageOut == null) return;
            bool points = VoPoints, variable = VariableSource;
            foreach (var c in new[] { sectionVoScaling, nudVoScale, nudVoOffset, sldVoTestValue }) gridVoltageOut.SetVisible(c, !points);
            foreach (var c in new Control[] { nudVoAmplitude, chkVoWrap360, chkVoSinCos }) gridVoltageOut.SetVisible(c, !points && !variable);
            foreach (var c in new[] { sectionVoPoints, nudVoMin, nudVoMax, nudVoMaxGauge, voScale, sldVoTestVolts }) gridVoltageOut.SetVisible(c, points);
            foreach (var c in new Control[] { btnVoSetPoint, lblVoLive, lblVoPointsHint }) gridVoltageOut.SetVisible(c, points && !variable);
            gridVoltageOut.SetVisible(sldVoInterval, !variable);
        }

        // ── Fields ────────────────────────────────────────────────────────────────

        private void ResetVoltageOutEditor()
        {
            if (pnlAdvancedProperties_VoltageOut == null) return;
            _voTest.Stop();
            ShowVoltageOut(NewVoltageOut());
        }

        private void ShowVoltageOut(PhidgetsVoltageOutputInst v)
        {
            _voLoading = true;
            try
            {
                cboVoMode.SelectedIndex = (int)v.Mode;
                sldVoInterval.Value = v.Interval;
                SetNud(nudVoScale, v.ScaleFactor);
                SetNud(nudVoOffset, v.Offset);
                SetNud(nudVoAmplitude, v.AmplitudeVolts);
                SetNud(nudVoMin, v.MinVoltage);
                SetNud(nudVoMax, v.MaxVoltage);
                chkVoSinCos.Checked = v.UseSinCos;
                chkVoWrap360.Checked = v.WrapDegrees360;
                UpdateVoTestScale();
                SetNud(nudVoMaxGauge, v.MaxGaugeValue);
                voScale.ShowPoints(v.InputPoints, v.OutputPoints);
                KeepPointsWithinMaxGauge();
                sldVoTestVolts.SetQuietly(0);   // (kept within its range)
                sldVoTestValue.SetQuietly(v.UseSinCos ? -v.Offset * v.ScaleFactor : 0);
            }
            finally { _voLoading = false; }
            ShowVoltageOutRows();
        }

        /// <summary>Puts the form into <paramref name="v"/>; what the other mode uses is kept too. Returns what is wrong, or null.</summary>
        private string ReadVoltageOutFields(PhidgetsVoltageOutputInst v)
        {
            v.Mode = (VoltageOutputMode)Math.Max(0, cboVoMode.SelectedIndex);
            v.InputPoints = voScale.Count > 0 ? voScale.GaugeValues.ToList() : null;
            v.OutputPoints = voScale.Count > 0 ? voScale.Positions.ToList() : null;
            v.MinVoltage = (double)nudVoMin.Value;
            v.MaxVoltage = (double)nudVoMax.Value;
            v.MaxGaugeValue = (double)nudVoMaxGauge.Value;
            v.ScaleFactor = (double)nudVoScale.Value;
            v.Offset = (double)nudVoOffset.Value;
            v.Interval = (int)sldVoInterval.ValueOr(v.Interval);
            v.AmplitudeVolts = (double)nudVoAmplitude.Value;
            v.UseSinCos = chkVoSinCos.Checked && !VariableSource;   // a Link drives one channel
            v.WrapDegrees360 = chkVoWrap360.Checked;

            string problem = PhidgetsVoltageOutput.ProblemWith(v);
            if (problem == null && v.Mode == VoltageOutputMode.Points && v.OutputPoints.Any(p => p < v.MinVoltage || p > v.MaxVoltage))
                problem = "A point of the gauge scale is outside Min / Max voltage: move it, or widen the range.";
            return problem;
        }

        // For the shared save: everything is checked before the config is touched
        private bool TryReadVoltageOut(PhidgetsVoltageOutputInst into)
        {
            string problem = ReadVoltageOutFields(into);
            if (problem == null) return true;
            MessageBox.Show(problem, "Voltage Out", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        // ── The gauge in ProSim ───────────────────────────────────────────────────

        private string VoGaugeName => VariableSource ? "" : ProsimRefCatalog.WithPrefix(txtDeviceProsimRef.Text, ProsimRefCatalog.Gauges);

        // A new scale starts at the marks of the gauge, when known
        private void StartVoAtKnownMarks()
        {
            if (!VoPoints || voScale.Count > 0 || !GaugeMarks.TryGet(VoGaugeName, out var marks)) return;
            voScale.StartFrom(marks);
            SetNud(nudVoMaxGauge, marks.Max());
        }

        // The graph ends at Max gauge value, which is never below a point
        private void KeepPointsWithinMaxGauge()
        {
            double top = voScale.GaugeValues.DefaultIfEmpty(0).Max();
            if (top > (double)nudVoMaxGauge.Value) SetNud(nudVoMaxGauge, top);
            voScale.SetGaugeMax((double)nudVoMaxGauge.Value);
        }

        private void ShowVoGauge()
        {
            var now = GaugeNow(VoGaugeName);
            voScale.SetLive(now);
            voScale.SetOutput(_voTestOut?.TargetVolts);
            btnVoSetPoint.Enabled = now != null && _voTestOut != null;
            ShowGaugeText(lblVoLive, voScale, VoGaugeName, now, "Pick the ProSim DataRef first.");
        }

        // ── Manual test ───────────────────────────────────────────────────────────
        // Runs its own output with the values on screen (the running one on that channel, or the link that drives it, lends it meanwhile)
        private LiveTest _voTest;
        private PhidgetsVoltageOutput _voTestOut;      // set while the test runs
        private List<PhidgetDevice> _voTestLent;

        // The gauge values that give a voltage (or an angle) the output can show
        internal static (double Min, double Max) TestValueRange(PhidgetsVoltageOutputInst s)
        {
            double ValueAt(double result) => (result - s.Offset) * s.ScaleFactor;
            if (s.UseSinCos && s.ScaleFactor != 0)
            {
                double a = ValueAt(s.WrapDegrees360 ? 0 : -180), b = ValueAt(s.WrapDegrees360 ? 360 : 180);
                return (Math.Min(a, b), Math.Max(a, b));
            }
            double top = ValueAt(s.ScaleFactor > 0 ? 10 : -10);   // values below 0 count as 0
            return top > 0 ? (0, top) : (0, 1);
        }

        private void UpdateVoTestScale()
        {
            void Scale(SettingSlider slider, double min, double max)
            {
                if (!(min < max)) return;
                slider.SetStep(NiceStep(max - min) / 10);
                slider.SetRange(min, max);
                slider.SetLimits(min, max);
                slider.SetRange(min, max);   // (the limits may have cut it to the old scale)
            }
            double lo = (double)nudVoMin.Value, hi = (double)nudVoMax.Value;
            voScale.SetPositionRange(lo, hi);
            Scale(sldVoTestVolts, lo, hi);

            var s = new PhidgetsVoltageOutputInst
            {
                ScaleFactor = (double)nudVoScale.Value, Offset = (double)nudVoOffset.Value,
                UseSinCos = chkVoSinCos.Checked && !VariableSource, WrapDegrees360 = chkVoWrap360.Checked,
            };
            var values = TestValueRange(s);
            Scale(sldVoTestValue, values.Min, values.Max);
        }

        // The settings on screen, on top of those of the saved mapping that the form does not show (channels, smoothing)
        private PhidgetsVoltageOutputInst VoTestSettings()
        {
            var saved = (lstDevices.SelectedItem as DeviceListItem)?.Tag as PhidgetsVoltageOutputInst;
            var s = saved?.Clone() ?? new PhidgetsVoltageOutputInst();
            ReadVoltageOutFields(s);
            return s;
        }

        private void VoSettingChanged()
        {
            if (_voLoading) return;
            UpdateVoTestScale();
            if (_voTestOut == null) return;
            var s = VoTestSettings();
            if (s.Mode == VoltageOutputMode.Points && PhidgetsVoltageOutput.RangeProblem(s) != null) return;   // still being typed
            _voTestOut.Apply(s);
            MoveVoTest();
        }

        private void MoveVoTest()
        {
            if (_voTestOut == null) return;
            if (VoPoints) _voTestOut.GotoVolts(sldVoTestVolts.Value);   // by voltage: the scale may still be being made
            else _voTestOut.GotoValue(sldVoTestValue.Value, "test");
        }

        // Outputs and Links are about to be re-created from the config, the lent ones too: do not re-open them first
        private void StopVoTestForReload()
        {
            if (_voTest.Running) _voTestLent = null;
            _voTest.Stop();
        }

        private async System.Threading.Tasks.Task StartVoTest()
        {
            var hub = SelectedHub();
            var settings = VoTestSettings();
            string problem = hub == null ? "Select a Phidget first."
                : settings.Mode == VoltageOutputMode.Points ? PhidgetsVoltageOutput.RangeProblem(settings)
                : settings.ScaleFactor == 0 ? "The scale factor cannot be 0."
                : null;
            if (problem != null)
            {
                MessageBox.Show(problem, "Test", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int port = (int)nudDeviceHubPort.Value;
            string hubText = HubText(hub);
            _voTest.StillValid = () => cboDeviceHub.Text == hubText && (int)nudDeviceHubPort.Value == port;
            await _voTest.StartAsync(async undo =>
            {
                await _deviceWork;   // the previous test may still be closing its channel
                var output = new PhidgetsVoltageOutput(hub.Serial, port, "test", _prosim.Connection, followRef: false);
                output.Apply(settings);
                output.ErrorLog += DisplayErrorLog;

                var live = _devices.VoltageOutputs.Concat<PhidgetDevice>(_devices.Links);
                _voTestLent = await System.Threading.Tasks.Task.Run(() => _devices.Lend(live, output.ChannelKeys.ToArray()));
                undo(() => { var lent = _voTestLent; _voTestLent = null; GiveBack(lent); });
                undo(() =>
                {
                    _voTestOut = null;
                    // Closing can take seconds: in the background, before the lent output is opened again (or the app exits)
                    if (_closing) QueueDcCleanup(output.Close);
                    else QueueDeviceWork("closing the voltage test", output.Close);
                });
                await output.Open();
                if (!output.Attached) throw new Exception("no voltage output answered on this port");

                _voTestOut = output;
                VoSettingChanged();   // what was changed while it connected; goes to where the slider is
            }, "Could not open the output");
        }

        // Several times a second while the test runs
        private void ShowVoTestState()
        {
            var o = _voTestOut;
            if (o == null) return;
            if (!o.Attached) { _voTest.SetStatus("Voltage output not attached", Theme.Danger); return; }
            if (o.UseSinCos)
            {
                var now = o.CurrentAngle;
                _voTest.SetStatus($"Angle {now.Angle:0.#}° · SIN {now.Sin:0.00} V · COS {now.Cos:0.00} V", Theme.Success);
                return;
            }
            var range = o.ModuleRange;
            bool beyond = range != null && (o.TargetVolts < range.Value.Min - 0.005 || o.TargetVolts > range.Value.Max + 0.005);
            _voTest.SetStatus($"Output {o.CurrentVolts:0.00} V" + (beyond ? $" · {o.TargetVolts:0.00} V is beyond this module ({range.Value.Min:0.##} to {range.Value.Max:0.##} V)" : ""),
                beyond ? Theme.Warning : Theme.Success);
        }
    }
}
