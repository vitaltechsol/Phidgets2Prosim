using System;
using System.Drawing;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    internal enum PointArrow { None, Up, Down, Left, Right }

    /// <summary>
    /// The arrows around the selected point of a graph, the only way to move it with the mouse: up and down, or left and right. Clicking
    /// the point itself only selects it, so it does not move by accident.
    /// </summary>
    internal sealed class PointArrows
    {
        private const int Near = 12, Far = 21, HalfWidth = 7;     // from the middle of the point
        private static readonly PointArrow[] All = { PointArrow.Up, PointArrow.Down, PointArrow.Left, PointArrow.Right };

        private Point _grabbedAt;
        private double _value, _min, _max;

        /// <summary>The arrow being dragged.</summary>
        public PointArrow Dragged { get; private set; }

        /// <summary>The arrow under the mouse (drawn darker).</summary>
        public PointArrow Hot { get; set; }

        public static bool IsVertical(PointArrow arrow) => arrow == PointArrow.Up || arrow == PointArrow.Down;

        public static Cursor CursorOf(PointArrow arrow) => IsVertical(arrow) ? Cursors.SizeNS : Cursors.SizeWE;

        private static Size Direction(PointArrow arrow)
            => arrow == PointArrow.Up ? new Size(0, -1) : arrow == PointArrow.Down ? new Size(0, 1)
             : arrow == PointArrow.Left ? new Size(-1, 0) : new Size(1, 0);

        // Not over the numbers around the graph: a point near an edge has only the opposite arrow, which moves it both ways too
        private static bool Fits(PointArrow arrow, PointF point, Rectangle plot)
        {
            switch (arrow)
            {
                case PointArrow.Up:    return point.Y - Far >= plot.Top - 8;
                case PointArrow.Down:  return point.Y + Far <= plot.Bottom + 3;
                case PointArrow.Left:  return point.X - Far >= plot.Left - 3;
                case PointArrow.Right: return point.X + Far <= plot.Right + 8;
                default: return false;
            }
        }

        /// <summary>The arrow at the mouse. <paramref name="vertical"/> false: this point has no up and down arrows.</summary>
        public static PointArrow At(Point mouse, PointF point, Rectangle plot, bool vertical = true)
        {
            float x = mouse.X - point.X, y = mouse.Y - point.Y;
            foreach (var arrow in All)
            {
                if (!Fits(arrow, point, plot) || (IsVertical(arrow) && !vertical)) continue;
                var d = Direction(arrow);
                float along = x * d.Width + y * d.Height, across = Math.Abs(x * d.Height) + Math.Abs(y * d.Width);
                if (along >= Near - 3 && along <= Far + 2 && across <= HalfWidth + 2) return arrow;
            }
            return PointArrow.None;
        }

        /// <summary>Starts dragging: the point's value in that direction, and the values at the two ends of the graph.</summary>
        public void Grab(PointArrow arrow, Point mouse, double value, double min, double max)
        {
            Dragged = arrow;
            _grabbedAt = mouse;
            _value = value;
            _min = min;
            _max = max;
        }

        public void Release() => Dragged = PointArrow.None;

        /// <summary>The value with the mouse here: moved as far as the mouse was, so the point does not jump to it.</summary>
        public double ValueAt(Point mouse, Rectangle plot, Func<double, double> round)
        {
            double moved = IsVertical(Dragged) ? (_grabbedAt.Y - mouse.Y) / (double)plot.Height : (mouse.X - _grabbedAt.X) / (double)plot.Width;
            if (moved == 0) return _value;      // exactly as it was
            return Within(round(Within(_value) + moved * (_max - _min)));
        }

        private double Within(double v) => Math.Max(_min, Math.Min(_max, v));

        public void Draw(Graphics g, PointF point, Rectangle plot, bool vertical = true)
        {
            foreach (var arrow in All)
            {
                if (!Fits(arrow, point, plot) || (IsVertical(arrow) && !vertical)) continue;
                var d = Direction(arrow);
                PointF P(int along, int across) => new PointF(point.X + d.Width * along + d.Height * across, point.Y + d.Height * along + d.Width * across);
                var shape = new[] { P(Far, 0), P(Near, -HalfWidth), P(Near, HalfWidth) };
                using (var edge = new Pen(Color.White, 3f)) g.DrawPolygon(edge, shape);     // stands out from the line below it
                using (var fill = new SolidBrush(arrow == Dragged || arrow == Hot ? Theme.AccentDark : Theme.Accent)) g.FillPolygon(fill, shape);
            }
        }
    }
}
