using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Phidget22;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>PhidgetsServoInst at runtime: gauge value to servo position, and its life in the device service.</summary>
    public class PhidgetsServoTests
    {
        private static PhidgetsServoInst Inst(double[] gauge = null, double[] positions = null, bool reversed = false, string target = null)
            => new PhidgetsServoInst
            {
                Serial = Sim.NextSerial(), HubPort = 0, Channel = 2, RefTargetPos = target,
                InputPoints = gauge?.ToList(), OutputPoints = positions?.ToList(), Reversed = reversed,
            };

        [Theory]
        [InlineData(-5, 20)]      // held at the first point
        [InlineData(0, 20)]
        [InlineData(2.5, 40)]
        [InlineData(5, 60)]
        [InlineData(10, 160)]
        [InlineData(99, 160)]     // and at the last one
        public void Gauge_values_follow_the_points(double value, double expected)
            => Assert.Equal(expected, PhidgetsServo.PositionFor(value, Inst(new[] { 0.0, 5, 10 }, new[] { 20.0, 60, 160 })), 9);

        [Theory]
        [InlineData(-3, 0)]
        [InlineData(90, 90)]
        [InlineData(500, 180)]
        public void Without_points_the_gauge_value_is_the_position_within_the_range(double value, double expected)
            => Assert.Equal(expected, PhidgetsServo.PositionFor(value, Inst()), 9);

        [Fact]
        public void Positions_can_go_down_and_below_zero()
        {
            var s = Inst(new[] { -10.0, 10 }, new[] { 45.0, -45 });
            s.MinPosition = -90; s.MaxPosition = 90;
            Assert.Equal(22.5, PhidgetsServo.PositionFor(-5, s), 9);
            Assert.Equal(-45, PhidgetsServo.PositionFor(10, s), 9);
        }

        [Fact]
        public void Reversed_mirrors_within_the_range()
        {
            var s = Inst(reversed: true);
            s.MinPosition = 20;
            Assert.Equal(180, PhidgetsServo.Mirror(20, s));
            Assert.Equal(50, PhidgetsServo.Mirror(PhidgetsServo.Mirror(50, s), s));
            Assert.Equal(20, PhidgetsServo.Mirror(20, new PhidgetsServoInst()));
        }

        [Fact]
        public void Unusable_settings_are_refused()
        {
            Assert.Null(PhidgetsServo.ProblemWith(new PhidgetsServoInst()));
            Assert.Contains("Min position", PhidgetsServo.ProblemWith(new PhidgetsServoInst { MinPosition = 180 }));
            Assert.Contains("pulse", PhidgetsServo.ProblemWith(new PhidgetsServoInst { MinPulseWidth = 2500 }));
            Assert.Contains("same count", PhidgetsServo.ProblemWith(Inst(new[] { 0.0, 1 }, new[] { 0.0 })));
            Assert.Contains("same count", PhidgetsServo.ProblemWith(Inst(new[] { 0.0, 1 })));
            Assert.Contains("go up", PhidgetsServo.ProblemWith(Inst(new[] { 0.0, 5, 5 }, new[] { 0.0, 1, 2 })));
        }

        [Theory]
        [InlineData(600, 2400, 1000, 2000)]
        [InlineData(100, 500, 1000, 2000)]     // both below the current range
        [InlineData(2500, 3000, 1000, 2000)]   // both above it
        public void A_new_range_never_crosses_the_old_one(double min, double max, double curMin, double curMax)
        {
            PhidgetsServo.SetSpan(min, max, curMax,
                v => { Assert.True(v < curMax); curMin = v; },
                v => { Assert.True(v > curMin); curMax = v; });
            Assert.Equal((min, max), (curMin, curMax));
        }

        [Theory]
        [InlineData(5, RCServoVoltage.Volts_5_0)]
        [InlineData(6, RCServoVoltage.Volts_6_0)]
        [InlineData(7.4, RCServoVoltage.Volts_7_4)]
        public void Voltage_is_one_of_the_controllers_choices(double volts, RCServoVoltage expected)
            => Assert.Equal(expected, PhidgetsServo.VoltageOf(volts));

        [Fact]
        public void It_follows_the_gauge_until_it_is_closed()
        {
            string name = "system.gauge." + Sim.UniqueVar("G_SERVO");
            var servo = new PhidgetsServo(Inst(new[] { 0.0, 10 }, new[] { 0.0, 100 }, target: name), Sim.Connection);
            var gauge = PhidgetDevice.SharedRef(name, 50, Sim.Connection);
            Assert.Null(servo.Target);          // released until ProSim sends a value
            Sim.Push(gauge, 5.0);
            Assert.Equal(50, servo.Target.Value, 9);

            // A save re-creates it: the new one takes the value the gauge already has
            var next = new PhidgetsServo(Inst(new[] { 0.0, 10 }, new[] { 0.0, 180 }, target: name), Sim.Connection);
            Assert.Equal(90, next.Target.Value, 9);

            servo.Close();
            Sim.Push(gauge, 10.0);
            Assert.Equal(50, servo.Target.Value, 9);
            Assert.Equal(180, next.Target.Value, 9);
        }

        [Fact]
        public void The_gauge_prefix_is_added_when_left_out()
            => Assert.Equal("system.gauge.G_X", new PhidgetsServo(Inst(target: "G_X"), Sim.Connection).ProsimDataRef);

        // ── Device service ──────────────────────────────────────────────────────

        private const string TwoServos = @"
PhidgetsServoInstances:
  - Serial: 2301
    HubPort: 0
    Channel: 0
    RefTargetPos: system.gauge.G_SERVO_ONE
  - Serial: 2301
    HubPort: 0
    Channel: 1
    RefTargetPos: system.gauge.G_SERVO_TWO
";

        [Fact]
        public void Servos_open_with_the_motors_and_a_save_only_replaces_what_changed()
        {
            var s = new PhidgetsDeviceService(Sim.Connection);
            Sim.Detached(() => s.LoadOutputDevices(Yaml.Parse(TwoServos)));
            var (one, two) = (s.Servos[0], s.Servos[1]);
            Assert.True(PhidgetDevice.IsOpening(one));    // queued
            Assert.False(PhidgetDevice.IsInUse(one));
            Assert.Equal(2, Sim.Detached(() => s.StartMotors()));
            Assert.True(PhidgetDevice.IsInUse(one));

            var edited = Yaml.Parse(TwoServos.Replace("G_SERVO_TWO", "G_SERVO_2B"));
            Assert.True(Sim.Detached(() => s.ReloadCategory("Servos", edited, false)));
            Assert.Same(one, s.Servos[0]);
            Assert.NotSame(two, s.Servos[1]);
            Assert.True(PhidgetDevice.IsInUse(s.Servos[1]));   // opened right away
            Assert.False(PhidgetDevice.IsInUse(two));
            Assert.Equal(2, s.GetStatusEntries(edited).Count(e => e.Category == "Servos"));
        }

        [Fact]
        public void A_servo_replaced_before_the_motors_start_is_never_opened()
        {
            var s = new PhidgetsDeviceService(Sim.Connection);
            Sim.Detached(() => s.LoadOutputDevices(Yaml.Parse(TwoServos)));
            var old = s.Servos[0];
            Sim.Detached(() => s.ReloadCategory("Servos", Yaml.Parse(TwoServos.Replace("Channel: 0", "Channel: 5")), false));
            Assert.False(PhidgetDevice.IsInUse(s.Servos[0]));  // still waits for the motors
            Sim.Detached(() => s.StartMotors());
            Assert.True(PhidgetDevice.IsInUse(s.Servos[0]));
            Assert.False(PhidgetDevice.IsInUse(old));
        }

        [Fact]
        public void The_editor_test_borrows_only_the_servo_on_its_channel()
        {
            var s = new PhidgetsDeviceService(Sim.Connection);
            Sim.Detached(() => { s.LoadOutputDevices(Yaml.Parse(TwoServos)); s.StartMotors(); });
            var lent = Sim.Detached(() => s.Lend(s.Servos, "2301:0:1"));
            Assert.Same(s.Servos[1], Assert.Single(lent));
            Assert.False(PhidgetDevice.IsInUse(s.Servos[1]));
            Sim.Detached(() => s.Resume(lent));
            Assert.True(PhidgetDevice.IsInUse(s.Servos[1]));
        }

        [Fact]
        public void A_broken_servo_is_reported_and_the_next_one_still_loads()
        {
            var s = new PhidgetsDeviceService(Sim.Connection);
            var log = new LogCapture(s);
            Sim.Detached(() => s.LoadOutputDevices(Yaml.Parse(TwoServos.Replace("Channel: 0", "Channel: 0\n    InputPoints: [0, 1]"))));
            Assert.Null(s.Servos[0]);
            Assert.NotNull(s.Servos[1]);
            Assert.Contains(log.Errors, e => e.Contains("servo config (index 0)"));
        }

        // ── Editor ──────────────────────────────────────────────────────────────

        [Fact]
        public void The_editor_shows_and_saves_every_setting() => VoltageCurveUITests.WithForm(form =>
        {
            var repo = R.Get<ConfigRepository>(form, "_config");
            var cfg = repo.Load() ?? new Config();
            var saved = new PhidgetsServoInst
            {
                Serial = 1, HubPort = 2, Channel = 3, RefTargetPos = "system.gauge.G_A", InputPoints = new List<double> { 0, 17 }, OutputPoints = new List<double> { 160, 20 },
                MinPosition = -20, MaxPosition = 200, MinPulseWidth = 600, MaxPulseWidth = 2400, Reversed = true, SpeedRamping = false,
                VelocityLimit = 12.345, Acceleration = 50000, Torque = 0.5, Voltage = 7.4, ReleaseAfterMs = 1500,
            };
            cfg.PhidgetsHubsInstances = new List<PhidgetsHubInst> { new PhidgetsHubInst { Name = "hub", Serial = 1 } };
            cfg.PhidgetsServoInstances = new List<PhidgetsServoInst> { saved };
            string before = ConfigYaml.TextOf(saved);
            Assert.Contains("system.gauge.G_A", before);
            R.Call(form, "WriteConfig", cfg);

            R.Set(form, "_activeDeviceCategory", "Servos");
            R.Call(form, "LoadDeviceListForCategory", "Servos");
            R.Get<DeviceGridList>(form, "lstDevices").SelectedIndex = 0;
            Assert.Equal("G_A", R.Get<Control>(form, "txtServoRefTarget").Text);   // shown and saved without the prefix, like other mappings
            R.Call(form, "SaveDeviceToConfig", 1, 2, 3, "");

            Assert.Equal(before.Replace("system.gauge.G_A", "G_A"), ConfigYaml.TextOf(Assert.Single(repo.Load().PhidgetsServoInstances)));
        });

        // ── Gauge scale graph ───────────────────────────────────────────────────

        private static GaugeScaleEditor Graph(double[] gauge = null, double[] positions = null)
        {
            var graph = new GaugeScaleEditor("Servo");
            graph.ShowPoints(gauge, positions);
            return graph;
        }

        private static void Mouse(GaugeScaleEditor graph, string what, float x, float y, MouseButtons button = MouseButtons.Left)
            => R.Call(graph, what, new MouseEventArgs(button, 1, (int)System.Math.Round(x), (int)System.Math.Round(y), 0));

        private static float Px(GaugeScaleEditor graph, string axis, double v) => (float)R.Call(graph, axis, v);

        [Fact]
        public void Set_point_adds_in_order_and_corrects_the_point_already_there()
        {
            var graph = Graph();
            graph.SetPoint(17, 150);
            graph.SetPoint(0, 20);
            graph.SetPoint(5.2, 70);
            Assert.Equal(new[] { 0, 5.2, 17 }, graph.GaugeValues);
            Assert.Equal(new[] { 20.0, 70, 150 }, graph.Positions);

            graph.SetPoint(5.25, 66);     // the same mark again: ProSim is never exactly there twice
            Assert.Equal(new[] { 0, 5.2, 17 }, graph.GaugeValues);
            Assert.Equal(new[] { 20.0, 66, 150 }, graph.Positions);
        }

        [Fact]
        public void Dragging_its_arrows_moves_a_point_between_its_neighbours_and_within_the_range()
        {
            var graph = Graph(new[] { 0.0, 5, 10 }, new[] { 20.0, 60, 160 });
            var picked = new List<double>();
            graph.PositionPicked += picked.Add;
            float x = Px(graph, "XToPx", 5), y = Px(graph, "YToPx", 60);
            Mouse(graph, "OnMouseDown", x, y);
            Mouse(graph, "OnMouseUp", x, y);
            Assert.Equal(60, picked.Last());       // a running test goes to the selected point
            Mouse(graph, "OnMouseDown", x, y - 16);
            Mouse(graph, "OnMouseMove", x, Px(graph, "YToPx", 120) - 16);
            Assert.InRange(graph.Positions[1], 118, 122);
            Mouse(graph, "OnMouseMove", 5000, -500);
            Mouse(graph, "OnMouseUp", 5000, -500);
            Assert.Equal(new[] { 0.0, 5, 10 }, graph.GaugeValues);
            Assert.Equal(180, graph.Positions[1]);
            Assert.Equal(180, picked.Last());      // and follows the arrow

            y = Px(graph, "YToPx", 180);
            Mouse(graph, "OnMouseDown", x + 16, y);
            Mouse(graph, "OnMouseMove", 5000, 5000);
            Mouse(graph, "OnMouseUp", 5000, 5000);
            Assert.InRange(graph.GaugeValues[1], 9.9, 9.9999);
            Assert.Equal(new[] { 20.0, 180, 160 }, graph.Positions);
        }

        [Fact]
        public void Clicking_the_line_adds_a_point_and_right_click_removes_it()
        {
            var graph = Graph(new[] { 0.0, 10 }, new[] { 0.0, 100 });
            Mouse(graph, "OnMouseDown", Px(graph, "XToPx", 5), Px(graph, "YToPx", 50));
            Mouse(graph, "OnMouseUp", Px(graph, "XToPx", 5), Px(graph, "YToPx", 50));
            Assert.Equal(3, graph.Count);
            Assert.InRange(graph.GaugeValues[1], 4.9, 5.1);
            Mouse(graph, "OnMouseDown", Px(graph, "XToPx", 5), Px(graph, "YToPx", 170));   // away from the line: nothing
            Mouse(graph, "OnMouseUp", Px(graph, "XToPx", 5), Px(graph, "YToPx", 170));
            Assert.Equal(3, graph.Count);
            Mouse(graph, "OnMouseDown", Px(graph, "XToPx", 5), Px(graph, "YToPx", graph.Positions[1]), MouseButtons.Right);
            Assert.Equal(new[] { 0.0, 10 }, graph.GaugeValues);
            graph.RemovePoint(1);
            Assert.Equal(2, graph.Count);          // the two ends stay
        }

        [Fact]
        public void Looking_at_a_scale_does_not_change_it()
        {
            var graph = Graph(new[] { -0.123456, 7.654321 }, new[] { 12.3456, 98.7654 });
            graph.PointsChanged += (s, e) => Assert.True(false, "changed");
            float x = Px(graph, "XToPx", 7.654321), y = Px(graph, "YToPx", 98.7654);
            Mouse(graph, "OnMouseDown", x, y);     // select only
            Mouse(graph, "OnMouseUp", x, y);
            graph.SetPositionRange(0, 120);
            graph.SetLive(30);
            Assert.Equal(new[] { -0.123456, 7.654321 }, graph.GaugeValues);
            Assert.Equal(new[] { 12.3456, 98.7654 }, graph.Positions);
        }

        [Fact]
        public void A_new_scale_follows_the_range_until_it_is_edited()
        {
            var graph = new GaugeScaleEditor("Volts");
            graph.SetPositionRange(-10, 5);
            Assert.True(graph.IsNew);
            Assert.Equal(new[] { 0.0, 64 }, graph.GaugeValues);
            Assert.Equal(new[] { -10.0, 5 }, graph.Positions);
            graph.SetGauge("G_OH_OUTFLOW_VALVE");
            Assert.Equal(new[] { -10, -2.5, 5 }, graph.Positions);

            graph.SetPoint(50, 1);
            Assert.False(graph.IsNew);
            Assert.Equal(new[] { 0.0, 50, 100 }, graph.GaugeValues);     // known marks are not placeholders
            graph.SetPositionRange(-10, 10);
            graph.SetGauge("G_OH_EGT");
            Assert.Equal(new[] { -10.0, 1, 5 }, graph.Positions);

            R.Get<Button>(graph, "_btnReset").PerformClick();
            graph.StartNew();
            Assert.Equal(new[] { 0.0, 1000, 1100 }, graph.GaugeValues);
        }

        [Fact]
        public void The_first_two_marks_set_replace_the_ends_it_started_with()
        {
            var graph = new GaugeScaleEditor("Volts");
            graph.SetPoint(0.25, 30);        // a gauge from 0 to 1: close to the end at 0, but not the same mark
            Assert.Equal(new[] { 0, 0.25, 64 }, graph.GaugeValues);
            graph.SetPoint(0.5, 60);
            Assert.Equal(new[] { 0.25, 0.5 }, graph.GaugeValues);
            Assert.Equal(new[] { 30.0, 60 }, graph.Positions);

            graph.StartNew();
            graph.SetPoint(30, 100);
            R.Get<NumericUpDown>(graph, "_nudY").Value = 90;      // edited by hand: the ends are meant now
            graph.SetPoint(40, 110);
            Assert.Equal(new[] { 0.0, 30, 40, 64 }, graph.GaugeValues);
        }

        [Fact]
        public void Adding_a_point_to_a_saved_servo_without_points_does_not_move_it()
        {
            var graph = Graph();
            Assert.Equal(0, graph.Count);
            float x = Px(graph, "XToPx", 90), y = Px(graph, "YToPx", 90);
            Mouse(graph, "OnMouseDown", x, y);
            Mouse(graph, "OnMouseUp", x, y);
            Assert.Equal(3, graph.Count);
            Assert.Equal((0.0, 180.0), (graph.GaugeValues[0], graph.GaugeValues[2]));
            Assert.Equal((0.0, 180.0), (graph.Positions[0], graph.Positions[2]));
            Assert.InRange(graph.Positions[1] - graph.GaugeValues[1], -1.5, 1.5);
        }

        [Fact]
        public void The_range_seen_from_ProSim_is_remembered_until_another_gauge()
        {
            var graph = Graph();
            foreach (var v in new double?[] { 5, 17, 0, null, 8 }) graph.SetLive(v);
            Assert.Equal((0.0, 17.0), (graph.SeenMin.Value, graph.SeenMax.Value));
            graph.ForgetLive();
            Assert.Null(graph.SeenMin);
        }

        [Fact]
        public void A_new_trim_servo_starts_at_the_known_marks_and_a_made_scale_is_kept() => VoltageCurveUITests.WithForm(form =>
        {
            var target = R.Get<Control>(form, "txtServoRefTarget");
            var graph = R.Get<GaugeScaleEditor>(form, "servoScale");
            target.Text = "system.gauge.G_MIP_FLAP";
            Assert.Equal(new[] { 0.0, 64 }, graph.GaugeValues);     // marks not known
            Assert.Equal(new[] { 0.0, 180 }, graph.Positions);
            target.Text = "system.gauge.G_PED_ELEV_TRIM";
            Assert.Equal(new[] { 0.0, 5, 10, 15, 17 }, graph.GaugeValues);
            Assert.Equal((0.0, 180.0), (graph.Positions.First(), graph.Positions.Last()));

            target.Text = "";
            graph.ShowPoints(null, null);
            target.Text = "G_PED_ELEV_TRIM";       // the usual, short name
            Assert.Equal(5, graph.Count);

            graph.SetPoint(5, 77);
            target.Text = "system.gauge.G_MIP_FLAP";
            target.Text = "system.gauge.G_PED_ELEV_TRIM";
            Assert.Equal(77, graph.Positions[1]);
        });
    }
}
