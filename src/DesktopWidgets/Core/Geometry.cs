using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace DesktopWidgets.Core
{
    // Screen rectangles are always physical pixels. Saved positions are monitor-relative DIPs.
    internal readonly struct Bounds
    {
        internal readonly int X, Y, Width, Height;
        internal int Right => X + Width;
        internal int Bottom => Y + Height;

        internal Bounds(int x, int y, int width, int height)
        {
            X = x; Y = y; Width = width; Height = height;
        }

        internal long Overlap(Bounds other)
        {
            long w = Math.Max(0, Math.Min(Right, other.Right) - Math.Max(X, other.X));
            long h = Math.Max(0, Math.Min(Bottom, other.Bottom) - Math.Max(Y, other.Y));
            return w * h;
        }

        internal Bounds Fit(Bounds work)
        {
            int width = Math.Min(Width, work.Width), height = Math.Min(Height, work.Height);
            return new Bounds(LayoutMath.Limit(X, work.X, work.Right - width),
                LayoutMath.Limit(Y, work.Y, work.Bottom - height), width, height);
        }

        internal Bounds ClipResize(Bounds work)
        {
            int x = Math.Max(X, work.X), y = Math.Max(Y, work.Y);
            return new Bounds(x, y, Math.Max(1, Math.Min(Right, work.Right) - x),
                Math.Max(1, Math.Min(Bottom, work.Bottom) - y));
        }

        public override string ToString() => $"{X},{Y} {Width}x{Height}";
    }

    internal sealed class Display
    {
        internal string Id { get; }
        internal string Device { get; }
        internal Bounds Work { get; }
        internal double Scale { get; }
        internal bool Primary { get; }
        internal int Px(double dip) => (int)Math.Round(dip * Scale, MidpointRounding.AwayFromZero);

        internal Display(string id, Bounds work, double scale, bool primary, string device = null)
        {
            Id = id; Work = work; Scale = scale; Primary = primary;
            Device = device ?? id;
        }
    }

    [DataContract]
    internal sealed class Position
    {
        [DataMember] public string Monitor = "";
        [DataMember] public double X = 24;
        [DataMember] public double Y = 24;
        [DataMember] public double Width = 312;
        [DataMember] public double Height = 184;

        internal Position Copy() => (Position)MemberwiseClone();
        internal Bounds Restore(IList<Display> displays)
        {
            var display = displays.FirstOrDefault(d => d.Id == Monitor) ??
                displays.FirstOrDefault(d => d.Device == Monitor) ?? LayoutMath.Primary(displays);
            return new Bounds(display.Work.X + display.Px(X), display.Work.Y + display.Px(Y),
                display.Px(Width), display.Px(Height)).Fit(display.Work);
        }

        internal static Position Save(Bounds rect, Display display)
        {
            var area = rect.Fit(display.Work);
            return new Position
            {
                Monitor = display.Id,
                X = (area.X - display.Work.X) / display.Scale,
                Y = (area.Y - display.Work.Y) / display.Scale,
                Width = Math.Max(LayoutMath.MinWidth, area.Width / display.Scale),
                Height = Math.Max(LayoutMath.MinHeight, area.Height / display.Scale)
            };
        }
    }

    [Flags]
    internal enum Edges { Move = 0, Left = 1, Top = 2, Right = 4, Bottom = 8 }

    internal static class LayoutMath
    {
        internal const int MinWidth = 184, MinHeight = 124;
        internal static int Limit(int value, int min, int max) => Math.Max(min, Math.Min(max, value));
        internal static Display Primary(IList<Display> displays) =>
            displays.FirstOrDefault(d => d.Primary) ?? displays.First();

        internal static Display Nearest(Bounds area, IList<Display> displays) =>
            displays.OrderByDescending(d => d.Work.Overlap(area)).ThenBy(d =>
            {
                long dx = Math.Max(0, Math.Max(area.X - d.Work.Right, d.Work.X - area.Right));
                long dy = Math.Max(0, Math.Max(area.Y - d.Work.Bottom, d.Work.Y - area.Bottom));
                return dx * dx + dy * dy;
            }).First();

        // Every mouse move uses the initial rectangle, so rounding and snapping never accumulate.
        internal static Bounds Drag(Bounds start, Edges edges, int dx, int dy, Display display,
            IEnumerable<Bounds> neighbors, int gridDip, bool align)
        {
            int left = start.X, top = start.Y, right = start.Right, bottom = start.Bottom;
            int grid = display.Px(gridDip), tolerance = display.Px(7);
            int minW = display.Px(MinWidth), minH = display.Px(MinHeight);
            var xs = new List<int> { display.Work.X, display.Work.Right };
            var ys = new List<int> { display.Work.Y, display.Work.Bottom };
            if (align)
                foreach (var other in neighbors)
                {
                    xs.Add(other.X); xs.Add(other.Right);
                    ys.Add(other.Y); ys.Add(other.Bottom);
                }
            else tolerance = 0;

            if (edges == Edges.Move)
            {
                left = Snap(left + dx, start.Width, xs, tolerance, grid, display.Work.X);
                top = Snap(top + dy, start.Height, ys, tolerance, grid, display.Work.Y);
                return new Bounds(left, top, start.Width, start.Height);
            }

            if ((edges & Edges.Left) != 0)
                left = Math.Min(right - minW, Snap(left + dx, 0, xs, tolerance, grid, display.Work.X));
            if ((edges & Edges.Right) != 0)
                right = Math.Max(left + minW, Snap(right + dx, 0, xs, tolerance, grid, display.Work.X));
            if ((edges & Edges.Top) != 0)
                top = Math.Min(bottom - minH, Snap(top + dy, 0, ys, tolerance, grid, display.Work.Y));
            if ((edges & Edges.Bottom) != 0)
                bottom = Math.Max(top + minH, Snap(bottom + dy, 0, ys, tolerance, grid, display.Work.Y));
            return new Bounds(left, top, right - left, bottom - top);
        }

        private static int Snap(int value, int size, List<int> guides, int tolerance, int grid, int origin)
        {
            int best = tolerance + 1, correction = 0;
            foreach (int guide in guides)
            {
                int near = guide - value, far = near - size;
                int delta = Math.Abs(near) < Math.Abs(far) ? near : far;
                if (Math.Abs(delta) < best) { best = Math.Abs(delta); correction = delta; }
            }
            if (best <= tolerance) return value + correction;
            return grid < 2 ? value : origin + (int)Math.Round((value - origin) / (double)grid) * grid;
        }
    }
}
