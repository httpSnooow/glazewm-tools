using System;
using System.Globalization;

namespace GlazeWindowAnimations
{
    public struct IntRect : IEquatable<IntRect>
    {
        public int X;
        public int Y;
        public int Width;
        public int Height;

        public IntRect(int x, int y, int width, int height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public int Right { get { return X + Width; } }
        public int Bottom { get { return Y + Height; } }
        public double CenterX { get { return X + Width * 0.5; } }
        public double CenterY { get { return Y + Height * 0.5; } }
        public bool IsEmpty { get { return Width <= 0 || Height <= 0; } }

        public bool IntersectsWith(IntRect other)
        {
            if (IsEmpty || other.IsEmpty)
                return false;

            return X < other.Right &&
                   Right > other.X &&
                   Y < other.Bottom &&
                   Bottom > other.Y;
        }

        public bool Equals(IntRect other)
        {
            return X == other.X && Y == other.Y && Width == other.Width && Height == other.Height;
        }

        public override bool Equals(object obj)
        {
            return obj is IntRect && Equals((IntRect)obj);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + X;
                h = h * 31 + Y;
                h = h * 31 + Width;
                h = h * 31 + Height;
                return h;
            }
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "({0},{1} {2}x{3})", X, Y, Width, Height);
        }
    }

    public static class AnimationMath
    {
        public static double EvaluateCubicBezier(double x1, double y1, double x2, double y2, double x)
        {
            if (double.IsNaN(x) || x <= 0.0)
                return 0.0;
            if (x >= 1.0)
                return 1.0;

            double cx = 3.0 * x1;
            double bx = 3.0 * (x2 - x1) - cx;
            double ax = 1.0 - cx - bx;

            double cy = 3.0 * y1;
            double by = 3.0 * (y2 - y1) - cy;
            double ay = 1.0 - cy - by;

            double t = SolveCurveX(ax, bx, cx, x);
            return ((ay * t + by) * t + cy) * t;
        }

        private static double SolveCurveX(double ax, double bx, double cx, double x)
        {
            double t = x;
            for (int i = 0; i < 8; i++)
            {
                double xEst = ((ax * t + bx) * t + cx) * t - x;
                if (Math.Abs(xEst) < 1e-6)
                    return t;

                double dEst = (3.0 * ax * t + 2.0 * bx) * t + cx;
                if (Math.Abs(dEst) < 1e-6)
                    break;

                double next = t - xEst / dEst;
                if (next < 0.0 || next > 1.0)
                    break;

                t = next;
            }

            double lo = 0.0;
            double hi = 1.0;
            t = x;
            for (int i = 0; i < 20; i++)
            {
                double xEst = ((ax * t + bx) * t + cx) * t;
                if (Math.Abs(xEst - x) < 1e-6)
                    return t;

                if (x > xEst)
                    lo = t;
                else
                    hi = t;

                t = 0.5 * (lo + hi);
            }

            return t;
        }

        public static IntRect LerpRect(IntRect start, IntRect target, double easedProgress)
        {
            if (easedProgress == 0.0)
                return start;
            if (easedProgress == 1.0)
                return target;

            int x = (int)Math.Round(start.X + (target.X - start.X) * easedProgress, MidpointRounding.AwayFromZero);
            int y = (int)Math.Round(start.Y + (target.Y - start.Y) * easedProgress, MidpointRounding.AwayFromZero);
            int w = (int)Math.Round(start.Width + (target.Width - start.Width) * easedProgress, MidpointRounding.AwayFromZero);
            int h = (int)Math.Round(start.Height + (target.Height - start.Height) * easedProgress, MidpointRounding.AwayFromZero);

            if (w < 1) w = 1;
            if (h < 1) h = 1;
            return new IntRect(x, y, w, h);
        }

        public static int ManhattanDelta(IntRect a, IntRect b)
        {
            return Math.Abs(a.X - b.X) +
                   Math.Abs(a.Y - b.Y) +
                   Math.Abs(a.Width - b.Width) +
                   Math.Abs(a.Height - b.Height);
        }
    }
}
