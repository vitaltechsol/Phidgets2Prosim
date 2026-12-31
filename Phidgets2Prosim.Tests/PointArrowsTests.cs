using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>Points of both graphs are moved with their arrows only.</summary>
    public class PointArrowsTests
    {
        private static void Mouse(Control graph, string what, float x, float y)
            => R.Call(graph, what, new MouseEventArgs(MouseButtons.Left, 1, (int)Math.Round(x), (int)Math.Round(y), 0));

        private static PointF At(Control graph, int point) => (PointF)R.Call(graph, "PointPx", point);

        private static void Select(Control graph, int point)
        {
            var p = At(graph, point);
            Mouse(graph, "OnMouseDown", p.X, p.Y);
            Mouse(graph, "OnMouseUp", p.X, p.Y);
        }

        // The arrows that can be grabbed around a point
        private static string Arrows(Control graph, int point)
        {
            var p = At(graph, point);
            return string.Join(" ", new[] { new Size(0, -16), new Size(0, 16), new Size(-16, 0), new Size(16, 0) }
                .Select(d => R.Call(graph, "ArrowAt", Point.Round(p) + d).ToString()).Where(a => a != "None"));
        }

        private static GaugeScaleEditor Gauge()
        {
            var graph = new GaugeScaleEditor("Volts");
            graph.SetPositionRange(0, 10);
            graph.ShowPoints(new[] { 0, 7.654321, 20 }, new[] { 0, 5.1234, 10 });
            return graph;
        }

        private static VoltageCurveEditor Curve()
        {
            var graph = new VoltageCurveEditor();
            graph.SetPoints(new[] { 0, 0.41234, 1 }, new[] { 0.0, 100, 255 });
            return graph;
        }

        [Fact]
        public void Clicking_a_point_selects_it_and_never_moves_it()
        {
            var gauge = Gauge();
            var curve = Curve();
            gauge.PointsChanged += (s, e) => Assert.True(false, "changed");
            curve.PointsChanged += (s, e) => Assert.True(false, "changed");
            foreach (var graph in new Control[] { gauge, curve })
                for (int i = 0; i < 3; i++)
                {
                    var p = At(graph, i);
                    Mouse(graph, "OnMouseDown", p.X + 3, p.Y - 3);
                    Mouse(graph, "OnMouseMove", p.X + 40, p.Y + 40);
                    Mouse(graph, "OnMouseUp", p.X + 40, p.Y + 40);
                    Assert.Equal(i, R.Get<int>(graph, "_selected"));
                }
            Assert.Equal(new[] { 0, 7.654321, 20 }, gauge.GaugeValues);
            Assert.Equal(new[] { 0, 5.1234, 10 }, gauge.Positions);
            Assert.Equal(new[] { 0, 0.41234, 1 }, curve.InputPoints);
            Assert.Equal(new[] { 0.0, 100, 255 }, curve.OutputPoints);
        }

        [Theory]
        [InlineData(-16)]
        [InlineData(16)]
        public void Up_and_down_does_not_move_it_across(int arrow)
        {
            var graph = Gauge();
            Select(graph, 1);
            var p = At(graph, 1);
            Mouse(graph, "OnMouseDown", p.X, p.Y + arrow);
            Mouse(graph, "OnMouseMove", p.X + 40, p.Y + arrow);
            Assert.Equal(new[] { 0, 5.1234, 10 }, graph.Positions);     // only grabbed: it does not jump to the mouse
            Mouse(graph, "OnMouseMove", p.X + 60, p.Y + arrow - 30);
            Assert.InRange(At(graph, 1).Y, p.Y - 31.5, p.Y - 28.5);
            Mouse(graph, "OnMouseMove", p.X - 60, p.Y + arrow + 30);
            Assert.InRange(At(graph, 1).Y, p.Y + 28.5, p.Y + 31.5);
            Mouse(graph, "OnMouseUp", p.X, 0);
            Assert.Equal(new[] { 0, 7.654321, 20 }, graph.GaugeValues);
        }

        [Theory]
        [InlineData(-16)]
        [InlineData(16)]
        public void Left_and_right_does_not_move_it_up_or_down(int arrow)
        {
            var graph = Gauge();
            Select(graph, 1);
            var p = At(graph, 1);
            Mouse(graph, "OnMouseDown", p.X + arrow, p.Y);
            Mouse(graph, "OnMouseMove", p.X + arrow, p.Y - 40);
            Assert.Equal(new[] { 0, 7.654321, 20 }, graph.GaugeValues);
            Mouse(graph, "OnMouseMove", p.X + arrow + 30, p.Y - 60);
            Assert.InRange(At(graph, 1).X, p.X + 28.5, p.X + 31.5);
            Mouse(graph, "OnMouseMove", p.X + arrow - 30, p.Y + 60);
            Assert.InRange(At(graph, 1).X, p.X - 31.5, p.X - 28.5);
            Mouse(graph, "OnMouseUp", p.X, p.Y);
            Assert.Equal(new[] { 0, 5.1234, 10 }, graph.Positions);
        }

        [Fact]
        public void Only_the_selected_point_has_arrows_and_none_outside_the_graph()
        {
            var graph = Gauge();
            Assert.Equal("", Arrows(graph, 1));
            Select(graph, 1);
            Assert.Equal("Up Down Left Right", Arrows(graph, 1));
            Select(graph, 0);
            Assert.Equal("Up Left Right", Arrows(graph, 0));     // the ends can be moved outwards
            Select(graph, 2);
            Assert.Equal("Down Left Right", Arrows(graph, 2));
        }

        [Fact]
        public void The_voltage_in_curve_moves_the_same_way_with_its_ends_only_across()
        {
            var graph = Curve();
            Select(graph, 0);
            Assert.Equal("Right", Arrows(graph, 0));
            Select(graph, 2);
            Assert.Equal("Left", Arrows(graph, 2));
            Select(graph, 1);
            Assert.Equal("Up Down Left Right", Arrows(graph, 1));

            var p = At(graph, 1);
            Mouse(graph, "OnMouseDown", p.X, p.Y - 16);
            Mouse(graph, "OnMouseMove", p.X + 50, p.Y - 46);
            Mouse(graph, "OnMouseUp", p.X + 50, p.Y - 46);
            Assert.InRange(At(graph, 1).Y, p.Y - 31.5, p.Y - 28.5);
            Assert.Equal(new[] { 0, 0.41234, 1 }, graph.InputPoints);

            double[] outputs = graph.OutputPoints;
            p = At(graph, 1);
            Mouse(graph, "OnMouseDown", p.X + 16, p.Y);
            Mouse(graph, "OnMouseMove", p.X + 46, p.Y + 50);
            Mouse(graph, "OnMouseUp", p.X + 46, p.Y + 50);
            Assert.InRange(At(graph, 1).X, p.X + 28.5, p.X + 31.5);
            Assert.Equal(outputs, graph.OutputPoints);
        }
    }
}
