using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>Voltage Out: the Points mode, the editor, and the test that borrows the running output.</summary>
    public class VoltageOutPointsTests
    {
        private static PhidgetsVoltageOutputInst Points(double[] gauge, double[] volts, double min = 0, double max = 10)
            => new PhidgetsVoltageOutputInst
            {
                Mode = VoltageOutputMode.Points, InputPoints = gauge?.ToList(), OutputPoints = volts?.ToList(), MinVoltage = min, MaxVoltage = max,
            };

        private static PhidgetsVoltageOutput Make(PhidgetsVoltageOutputInst s)
        {
            var vo = new PhidgetsVoltageOutput(Sim.NextSerial(), -1, "test", Sim.Connection, followRef: false);
            vo.Apply(s);
            return vo;
        }

        // ── Values ──────────────────────────────────────────────────────────────

        [Theory]
        [InlineData(-5, 1)]        // held at the first point
        [InlineData(0, 1)]
        [InlineData(50, 2)]
        [InlineData(100, 3)]
        [InlineData(150, 6)]
        [InlineData(200, 9)]
        [InlineData(999, 9)]       // held at the last point
        public void Volts_follow_the_points(double value, double expected)
        {
            var s = Points(new[] { 0.0, 100, 200 }, new[] { 1.0, 3, 9 });
            Assert.Equal(expected, PhidgetsVoltageOutput.VoltsFor(value, s), 9);
            var vo = Make(s);
            vo.GotoValue(value, "G_X");
            Assert.Equal(expected, vo.TargetVolts, 9);
        }

        [Fact]
        public void Negative_values_and_volts_work_and_stay_in_the_range()
        {
            var s = Points(new[] { -20.0, 20 }, new[] { 10.0, -10 }, -8, 10);
            Assert.Equal(5, PhidgetsVoltageOutput.VoltsFor(-10, s), 9);
            Assert.Equal(-8, PhidgetsVoltageOutput.VoltsFor(20, s), 9);
        }

        [Fact]
        public void Points_ignore_the_scaling_settings_and_never_drive_a_sin_cos_pair()
        {
            var s = Points(new[] { 0.0, 10 }, new[] { 0.0, 10 });
            s.ScaleFactor = 0; s.Offset = 7; s.UseSinCos = true;
            var vo = Make(s);
            Assert.False(vo.UseSinCos);
            vo.GotoValue(4, "G_X");
            Assert.Equal(4, vo.TargetVolts, 9);
        }

        [Fact]
        public void Unusable_points_are_refused_but_do_not_matter_when_scaling()
        {
            foreach (var bad in new[]
            {
                Points(null, null), Points(new[] { 1.0 }, new[] { 1.0 }), Points(new[] { 0.0, 1 }, new[] { 1.0 }),
                Points(new[] { 1.0, 1 }, new[] { 0.0, 1 }), Points(new[] { 0.0, 1 }, new[] { 0.0, 1 }, 5, 5), Points(new[] { 0.0, 1 }, new[] { 0.0, 1 }, 0, 24),
            })
            {
                Assert.NotNull(PhidgetsVoltageOutput.ProblemWith(bad));
                Assert.Equal(0, PhidgetsVoltageOutput.VoltsFor(1, bad));
                bad.Mode = VoltageOutputMode.Scaling;
                Assert.Null(PhidgetsVoltageOutput.ProblemWith(bad));
            }
        }

        [Fact]
        public void A_link_drives_the_gauge_through_its_points()
            => Assert.Equal(6, new LinkMapping(null, Points(new[] { 0.0, 100, 200 }, new[] { 1.0, 3, 9 })).Output(150), 9);

        [Fact]
        public void SinCos_writes_a_first_value_of_zero_degrees()
        {
            var vo = Make(new PhidgetsVoltageOutputInst { UseSinCos = true, Interval = 5 });
            vo.GotoValue(0, "G_PITCH");
            Assert.True(R.Get<System.Timers.Timer>(vo, "timer").Enabled);
        }

        [Fact]
        public void The_test_goes_to_a_voltage_whatever_the_points_say()
        {
            var vo = Make(Points(null, null));
            vo.GotoVolts(4);
            Assert.Equal(4, vo.TargetVolts);
        }

        [Fact]
        public void The_test_value_covers_what_fits_in_the_output()
        {
            Assert.Equal((0.0, 5000.0), Form1.TestValueRange(new PhidgetsVoltageOutputInst { ScaleFactor = 500 }));
            Assert.Equal((0.0, 80.0), Form1.TestValueRange(new PhidgetsVoltageOutputInst { ScaleFactor = 4, Offset = -10 }));
            Assert.Equal((-360.0, 360.0), Form1.TestValueRange(new PhidgetsVoltageOutputInst { ScaleFactor = 2, UseSinCos = true }));
            Assert.Equal((0.0, 360.0), Form1.TestValueRange(new PhidgetsVoltageOutputInst { UseSinCos = true, WrapDegrees360 = true }));
            Assert.Equal((0.0, 1.0), Form1.TestValueRange(new PhidgetsVoltageOutputInst { ScaleFactor = 0 }));
        }

        // ── Config and device service ───────────────────────────────────────────

        private const string Two = @"
PhidgetsVoltageOutputInstances:
  - Serial: 2401
    HubPort: 0
    ProsimDataRef: G_VO_ONE
    Mode: Points
    InputPoints: [0, 50, 100]
    OutputPoints: [-2, 1, 5]
    MinVoltage: -5
    MaxVoltage: 5
  - Serial: 2401
    HubPort: 1
    ProsimDataRef: system.gauge.G_VO_TWO
    UseSinCos: true
    CosHubPort: 2
";

        [Fact]
        public void Points_are_loaded_and_the_gauge_prefix_may_be_there_already()
        {
            var s = new PhidgetsDeviceService(Sim.Connection);
            Sim.Detached(() => s.LoadOutputDevices(Yaml.Parse(Two)));
            Assert.Equal(new[] { "system.gauge.G_VO_ONE", "system.gauge.G_VO_TWO" }, s.VoltageOutputs.Where(v => v != null).Select(v => v.ProsimDataRef));
            s.VoltageOutputs[0].GotoValue(75, "x");
            Assert.Equal(3, s.VoltageOutputs[0].TargetVolts, 9);
        }

        [Fact]
        public void Points_mode_without_points_is_reported_and_the_next_one_still_loads()
        {
            var s = new PhidgetsDeviceService(Sim.Connection);
            var log = new LogCapture(s);
            Sim.Detached(() => s.LoadOutputDevices(Yaml.Parse(Two.Replace("InputPoints: [0, 50, 100]", "").Replace("OutputPoints: [-2, 1, 5]", ""))));
            Assert.Null(s.VoltageOutputs[0]);
            Assert.NotNull(s.VoltageOutputs[1]);
            Assert.Contains(log.Errors, e => e.Contains("G_VO_ONE") && e.Contains("at least 2 points"));
        }

        [Theory]
        [InlineData("2401:0:0", 0)]
        [InlineData("2401:1:0", 1)]
        [InlineData("2401:2:0", 1)]     // its COS output
        public void The_editor_test_borrows_the_output_on_its_channel(string channel, int expected)
        {
            var s = new PhidgetsDeviceService(Sim.Connection);
            Sim.Detached(() => s.LoadOutputDevices(Yaml.Parse(Two)));
            Assert.Same(s.VoltageOutputs[expected], Assert.Single(Sim.Detached(() => s.Lend(s.VoltageOutputs, channel))));
        }

        // ── A save applies right away ───────────────────────────────────────────

        private static PhidgetsDeviceService Loaded(string yaml)
        {
            var s = new PhidgetsDeviceService(Sim.Connection);
            Sim.Detached(() => s.LoadOutputDevices(Yaml.Parse(yaml)));
            return s;
        }

        private static void Push(string gauge, double value) => Sim.Push(PhidgetDevice.SharedRef("system.gauge." + gauge, PhidgetsVoltageOutput.RefIntervalMs, Sim.Connection), value);

        [Fact]
        public void New_settings_go_to_the_running_output_which_stays_open()
        {
            string yaml = Two.Replace("G_VO_", "G_SAVE_A_");
            var s = Loaded(yaml);
            var (one, two) = (s.VoltageOutputs[0], s.VoltageOutputs[1]);
            Push("G_SAVE_A_ONE", 100);
            Assert.Equal(5, one.TargetVolts, 9);

            var edited = Yaml.Parse(yaml.Replace("[-2, 1, 5]", "[-2, 1, 3]"));
            Assert.True(Sim.Detached(() => s.ReloadCategory("Voltage Out", edited, false)));
            Assert.Same(one, s.VoltageOutputs[0]);
            Assert.Same(two, s.VoltageOutputs[1]);
            Assert.True(PhidgetDevice.IsInUse(one) && PhidgetDevice.IsInUse(two));
            Assert.Equal(3, one.TargetVolts, 9);        // without waiting for ProSim to send the gauge again

            // From points to scaling, too
            Sim.Detached(() => s.ReloadCategory("Voltage Out", Yaml.Parse(yaml.Replace("Mode: Points", "ScaleFactor: 50")), false));
            Assert.Same(one, s.VoltageOutputs[0]);
            Assert.Equal(2, one.TargetVolts, 9);
            Assert.Equal(2, s.GetStatusEntries(edited).Count(e => e.Category == "Voltage Out"));
        }

        [Fact]
        public void Another_port_or_gauge_opens_a_new_output_and_the_old_one_lets_go()
        {
            string yaml = Two.Replace("G_VO_", "G_SAVE_B_");
            var s = Loaded(yaml);
            Push("G_SAVE_B_ONE", 100);
            Push("G_SAVE_B_OTHER", 50);
            var old = s.VoltageOutputs[0];
            Sim.Detached(() => s.ReloadCategory("Voltage Out", Yaml.Parse(yaml.Replace("HubPort: 0", "HubPort: 5")), false));
            var moved = s.VoltageOutputs[0];
            Assert.NotSame(old, moved);
            Assert.False(PhidgetDevice.IsInUse(old));
            Assert.True(PhidgetDevice.IsInUse(moved));
            Assert.Equal(5, moved.TargetVolts, 9);      // the value ProSim sent before the save

            Push("G_SAVE_B_ONE", 50);
            Assert.Equal(5, old.TargetVolts, 9);        // no longer follows
            Assert.Equal(1, moved.TargetVolts, 9);

            Sim.Detached(() => s.ReloadCategory("Voltage Out", Yaml.Parse(yaml.Replace("HubPort: 0", "HubPort: 5").Replace("G_SAVE_B_ONE", "G_SAVE_B_OTHER")), false));
            Assert.NotSame(moved, s.VoltageOutputs[0]);
            Assert.Equal(1, s.VoltageOutputs[0].TargetVolts, 9);
        }

        [Fact]
        public void Deleted_or_given_to_a_link_it_is_closed()
        {
            foreach (string left in new[] { "", "\nPhidgetsVoltageOutputInstances:\n  - Serial: 2401\n    HubPort: 0\n    UserVariable: Dim\n" })
            {
                var s = Loaded(Two.Replace("G_VO_", "G_SAVE_C_"));
                var both = new[] { s.VoltageOutputs[0], s.VoltageOutputs[1] };
                Sim.Detached(() => s.ReloadCategory("Voltage Out", left == "" ? new Config() : Yaml.Parse(left), false));
                Assert.All(s.VoltageOutputs, v => Assert.Null(v));
                Assert.All(both, v => Assert.False(PhidgetDevice.IsInUse(v)));
            }
        }

        [Fact]
        public void After_a_test_it_is_back_at_the_value_ProSim_has_now()
        {
            var s = Loaded(Two.Replace("G_VO_", "G_SAVE_D_"));
            var one = s.VoltageOutputs[0];
            Push("G_SAVE_D_ONE", 100);
            var lent = Sim.Detached(() => s.Lend(s.VoltageOutputs, "2401:0:0"));
            Assert.False(PhidgetDevice.IsInUse(one));
            Push("G_SAVE_D_ONE", 50);
            Assert.Equal(5, one.TargetVolts, 9);
            Sim.Detached(() => s.Resume(lent));
            Assert.True(PhidgetDevice.IsInUse(one));
            Assert.Equal(1, one.TargetVolts, 9);
        }

        [Fact]
        public void Saved_after_a_test_a_new_one_replaces_the_lent_output()
        {
            string yaml = Two.Replace("G_VO_", "G_SAVE_E_");
            var s = Loaded(yaml);
            var one = s.VoltageOutputs[0];
            Sim.Detached(() => s.Lend(s.VoltageOutputs, "2401:0:0"));
            Sim.Detached(() => s.ReloadCategory("Voltage Out", Yaml.Parse(yaml), false));
            Assert.NotSame(one, s.VoltageOutputs[0]);
            Assert.True(PhidgetDevice.IsInUse(s.VoltageOutputs[0]));
        }

        // ── Editor ──────────────────────────────────────────────────────────────

        private static ConfigRepository Open(Form1 form, PhidgetsVoltageOutputInst saved)
        {
            var repo = R.Get<ConfigRepository>(form, "_config");
            var cfg = repo.Load() ?? new Config();
            cfg.PhidgetsHubsInstances = new List<PhidgetsHubInst> { new PhidgetsHubInst { Name = "hub", Serial = 1 } };
            cfg.PhidgetsVoltageOutputInstances = new List<PhidgetsVoltageOutputInst> { saved };
            R.Call(form, "WriteConfig", cfg);
            R.Set(form, "_activeDeviceCategory", "Voltage Out");
            R.Call(form, "LoadDeviceListForCategory", "Voltage Out");
            R.Get<DeviceGridList>(form, "lstDevices").SelectedIndex = 0;
            return repo;
        }

        public static IEnumerable<object[]> Saved => new[]
        {
            new PhidgetsVoltageOutputInst { ScaleFactor = 0.6667, Offset = -10.125, Interval = 5000, SmoothFactor = 0.3 },
            new PhidgetsVoltageOutputInst { ScaleFactor = 1090, UseSinCos = true, WrapDegrees360 = true, AmplitudeVolts = 7.5, CosHubPort = 3, SmoothAngleStep = 2 },
            new PhidgetsVoltageOutputInst   // the scaling is kept while it uses points
            {
                Mode = VoltageOutputMode.Points, InputPoints = new List<double> { 0, 17.123 }, OutputPoints = new List<double> { -4.5, 9.876 },
                MinVoltage = -5, MaxVoltage = 9.9, ScaleFactor = 26, Offset = 1,
            },
            new PhidgetsVoltageOutputInst { InputPoints = new List<double> { 0, 1 }, OutputPoints = new List<double> { 0, 5 } },   // and the points while it scales
        }.Select((v, i) => new object[] { i, v });

        [Theory, MemberData(nameof(Saved))]
        public void The_editor_shows_and_saves_every_setting(int _, PhidgetsVoltageOutputInst saved) => VoltageCurveUITests.WithForm(form =>
        {
            saved.Serial = 1; saved.HubPort = 2; saved.ProsimDataRef = "G_A";
            string before = ConfigYaml.TextOf(saved);
            var repo = Open(form, saved);
            R.Call(form, "SaveDeviceToConfig", 1, 2, 0, R.Get<Control>(form, "txtDeviceProsimRef").Text);
            Assert.Equal(before, ConfigYaml.TextOf(Assert.Single(repo.Load().PhidgetsVoltageOutputInstances)));
        });

        [Fact]
        public void Only_gauges_are_suggested() => VoltageCurveUITests.WithForm(form =>
        {
            Open(form, new PhidgetsVoltageOutputInst { Serial = 1, ProsimDataRef = "system.gauge.G_A" });
            var box = R.Get<ProsimRefBox>(form, "txtDeviceProsimRef");
            Assert.Equal(new[] { ProsimRefCatalog.Gauges }, box.Prefixes);
            Assert.Equal("G_A", box.Text);
        });

        [Fact]
        public void Each_mode_shows_its_own_rows() => VoltageCurveUITests.WithForm(form =>
        {
            Open(form, new PhidgetsVoltageOutputInst { Serial = 1, ProsimDataRef = "G_PED_ELEV_TRIM" });
            var grid = R.Get<FormGrid>(form, "gridVoltageOut");
            var mode = R.Get<ComboBox>(form, "cboVoMode");
            var graph = R.Get<GaugeScaleEditor>(form, "voScale");
            // (Visible is false for every control of a form that is not shown: ask for the control's own state)
            bool Shown(string field) => (bool)typeof(Control).GetMethod("GetState", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(R.Get<Control>(form, field), new object[] { 2 });

            Assert.Equal("Scaling", mode.Text);
            Assert.True(Shown("nudVoScale") && Shown("sldVoTestValue") && Shown("chkVoSinCos"));
            Assert.False(Shown("voScale") || Shown("sldVoTestVolts") || Shown("btnVoSetPoint"));

            mode.SelectedIndex = 1;
            Assert.False(Shown("nudVoScale") || Shown("sldVoTestValue") || Shown("chkVoSinCos"));
            Assert.True(Shown("voScale") && Shown("sldVoTestVolts") && Shown("btnVoSetPoint") && Shown("sldVoInterval"));
            Assert.Equal(new[] { 0.0, 5, 10, 15, 17 }, graph.GaugeValues);   // the marks of a known gauge, as for servos
        });

        [Theory]
        [InlineData("G_OH_EGT", new[] { 0.0, 1000, 1100 })]              // APU
        [InlineData("G_OH_OUTFLOW_VALVE", new[] { 0.0, 50, 100 })]
        [InlineData("G_OH_DUCT_PRESS_L", new[] { 0.0, 40, 80 })]
        [InlineData("G_OH_DUCT_PRESS_R", new[] { 0.0, 40, 80 })]
        [InlineData("G_MIP_BRAKE_PRESSURE", new[] { 0.0, 1000, 2000, 3000, 4000 })]
        public void Known_gauges_start_at_their_marks(string gauge, double[] marks) => VoltageCurveUITests.WithForm(form =>
        {
            Open(form, new PhidgetsVoltageOutputInst { Serial = 1, ProsimDataRef = gauge });
            R.Get<ComboBox>(form, "cboVoMode").SelectedIndex = 1;
            var graph = R.Get<GaugeScaleEditor>(form, "voScale");
            Assert.Equal(marks, graph.GaugeValues);

            R.Get<Control>(form, "txtServoRefTarget").Text = gauge;
            Assert.Equal(marks, R.Get<GaugeScaleEditor>(form, "servoScale").GaugeValues);
        });

        [Fact]
        public void The_end_points_give_the_range_of_the_graph_whatever_the_scale_factor() => VoltageCurveUITests.WithForm(form =>
        {
            var repo = Open(form, new PhidgetsVoltageOutputInst { Serial = 1, HubPort = 2, ProsimDataRef = "G_A", ScaleFactor = 500 });
            var graph = R.Get<GaugeScaleEditor>(form, "voScale");
            void Ends(double lo, double hi)
            {
                double room = (hi - lo) * 0.08;
                Assert.Equal(lo - room, R.Get<double>(graph, "_axisMin"), 6);
                Assert.Equal(hi + room, R.Get<double>(graph, "_axisMax"), 6);
            }
            R.Get<ComboBox>(form, "cboVoMode").SelectedIndex = 1;
            R.Get<NumericUpDown>(form, "nudVoScale").Value = 1090;
            Ends(0, 64);

            R.Get<NumericUpDown>(form, "nudVoMin").Value = -5;       // a new scale follows the limits, so it can always be saved
            R.Get<NumericUpDown>(form, "nudVoMax").Value = 8;
            R.Call(form, "SaveDeviceToConfig", 1, 2, 0, "G_A");
            var saved = repo.Load().PhidgetsVoltageOutputInstances.Single();
            Assert.Equal(new[] { 0.0, 64 }, saved.InputPoints);
            Assert.Equal(new[] { -5.0, 8 }, saved.OutputPoints);
            Assert.Null(PhidgetsVoltageOutput.ProblemWith(saved));

            graph.SetPoint(64, 7);
            R.Get<NumericUpDown>(graph, "_nudX").Value = 250;        // the last point, moved
            Ends(0, 250);
        });

        [Fact]
        public void A_saved_servo_without_points_keeps_going_to_the_gauge_value() => VoltageCurveUITests.WithForm(form =>
        {
            var graph = R.Get<GaugeScaleEditor>(form, "servoScale");
            var servo = new PhidgetsServoInst { RefTargetPos = "G_A" };
            R.Call(form, "ShowServo", servo, false);
            Assert.Null(R.Call(form, "ReadServoFields", servo));
            Assert.Null(servo.InputPoints);
            R.Call(form, "ResetServoEditor");
            Assert.Equal(2, graph.Count);          // a new one has a scale
        });
    }
}
