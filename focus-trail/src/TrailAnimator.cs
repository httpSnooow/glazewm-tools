using System;
using System.Collections.Generic;

namespace FocusTrail
{
    public struct IntRect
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
    }

    public struct GradientSpan
    {
        public PointF2 End;
        public float HeadStop;

        public GradientSpan(PointF2 end, float headStop)
        {
            End = end;
            HeadStop = headStop;
        }
    }

    public sealed class TrailFrame
    {
        public static readonly TrailFrame Finished = new TrailFrame(
            true,
            new PointF2(0f, 0f),
            new PointF2(0f, 0f),
            0f,
            0f,
            new PointF2[0],
            new IntRect(0, 0, 1, 1),
            new PointF2(0f, 0f),
            0f,
            0f,
            "smear",
            11f,
            22f,
            new PointF2[0],
            0f,
            false);

        public bool IsFinished { get; private set; }
        public PointF2 Head { get; private set; }
        public PointF2 Tail { get; private set; }
        public float Alpha { get; private set; }
        public float HeadRadius { get; private set; }
        public PointF2[] TaperedOutline { get; private set; }
        public IntRect Bounds { get; private set; }
        public PointF2 LandingCenter { get; private set; }
        public float LandingRadius { get; private set; }
        public float LandingAlpha { get; private set; }
        public string Style { get; private set; }
        public float CursorWidth { get; private set; }
        public float CursorHeight { get; private set; }
        public PointF2[] SmearHull { get; private set; }
        public float LandingExpand { get; private set; }
        public bool IsCurved { get; private set; }

        public TrailFrame(
            bool isFinished,
            PointF2 head,
            PointF2 tail,
            float alpha,
            float headRadius,
            PointF2[] taperedOutline)
            : this(
                isFinished,
                head,
                tail,
                alpha,
                headRadius,
                taperedOutline,
                TrailAnimator.ComputeBoundingRect(tail, head, headRadius, 0f),
                head,
                0f,
                0f,
                "comet",
                11f,
                22f,
                new PointF2[0],
                0f,
                false)
        {
        }

        public TrailFrame(
            bool isFinished,
            PointF2 head,
            PointF2 tail,
            float alpha,
            float headRadius,
            PointF2[] taperedOutline,
            IntRect bounds,
            PointF2 landingCenter,
            float landingRadius,
            float landingAlpha,
            string style,
            float cursorWidth,
            float cursorHeight,
            PointF2[] smearHull,
            float landingExpand,
            bool isCurved)
        {
            IsFinished = isFinished;
            Head = head;
            Tail = tail;
            Alpha = alpha;
            HeadRadius = headRadius;
            TaperedOutline = taperedOutline ?? new PointF2[0];
            Bounds = bounds;
            LandingCenter = landingCenter;
            LandingRadius = landingRadius;
            LandingAlpha = landingAlpha;
            Style = string.IsNullOrWhiteSpace(style) ? "smear" : style;
            CursorWidth = cursorWidth;
            CursorHeight = cursorHeight;
            SmearHull = smearHull ?? new PointF2[0];
            LandingExpand = landingExpand;
            IsCurved = isCurved;
        }
    }

    public sealed class TrailAnimator
    {
        private bool _isActive;
        private PointF2 _start;
        private PointF2 _control;
        private PointF2 _end;
        private bool _isCurved;
        private float _chordDistance;
        private long _startTimeMs;
        private int _durationMs;
        private float _headRadius;
        private float _glowSize;
        private float _borderWidth;
        private float _opacity;
        private string _easing;
        private string _style;
        private float _cursorWidth;
        private float _cursorHeight;
        private float _cornerRadius;
        private bool _landingPulse;
        private float _landingPulseOpacity;
        private PointF2 _lastHead;
        private IntRect _bounds;

        public bool IsActive
        {
            get { return _isActive; }
        }

        public PointF2? CurrentHead
        {
            get { return _isActive ? (PointF2?)_lastHead : null; }
        }

        public IntRect CurrentBounds
        {
            get { return _bounds; }
        }

        public PointF2? GetHeadAt(long nowMs)
        {
            if (!_isActive)
                return null;

            long elapsed = nowMs - _startTimeMs;
            if (elapsed < 0)
                elapsed = 0;

            float t = (float)elapsed / (float)_durationMs;
            if (t >= 1f)
                return null;

            float headT, tailT;
            EvaluateEasing(_easing, t, _chordDistance, out headT, out tailT);
            return EvalQuadBezier(_start, _control, _end, headT);
        }

        public void Start(PointF2 start, PointF2 end, TrailConfig config, long nowMs)
        {
            TrailConfig safeCfg = config ?? TrailConfig.CreateDefault();

            // Preserve incoming motion vector on chained mid-flight jumps (Neovide / Kitty ribbon continuity)
            PointF2? incomingTangent = TryGetLiveHeadTangent(nowMs);

            PointF2 control = Lerp(start, end, 0.5f);
            bool isCurved = false;
            float dist = PointF2.Distance(start, end);
            if (incomingTangent.HasValue && safeCfg.CurveStrength > 0.001f && dist >= 20f)
            {
                PointF2 newDir = new PointF2((end.X - start.X) / dist, (end.Y - start.Y) / dist);
                float dot = incomingTangent.Value.X * newDir.X + incomingTangent.Value.Y * newDir.Y;
                float turnWeight = dot < -0.75f ? 0.25f : 1.0f;
                float handleLen = ClampFloat(dist * safeCfg.CurveStrength * turnWeight, 24f, 240f);
                control = new PointF2(
                    start.X + incomingTangent.Value.X * handleLen,
                    start.Y + incomingTangent.Value.Y * handleLen);
                isCurved = (Math.Abs(dot) < 0.985f);
            }

            _start = start;
            _control = control;
            _end = end;
            _isCurved = isCurved;
            _chordDistance = dist;
            _startTimeMs = nowMs;
            _easing = string.IsNullOrWhiteSpace(safeCfg.Easing) ? "hyprland" : safeCfg.Easing;
            _style = string.IsNullOrWhiteSpace(safeCfg.Style) ? "smear" : safeCfg.Style;
            _cursorWidth = safeCfg.CursorWidth >= 4f ? safeCfg.CursorWidth : 11f;
            _cursorHeight = safeCfg.CursorHeight >= 4f ? safeCfg.CursorHeight : 22f;
            _cornerRadius = Math.Max(0f, safeCfg.CornerRadius);
            _borderWidth = Math.Max(0.5f, safeCfg.BorderWidth);
            _durationMs = ComputeEffectiveDurationMs(dist, safeCfg);
            _headRadius = safeCfg.HeadRadius > 0f ? safeCfg.HeadRadius : 7f;
            _glowSize = Math.Max(0f, safeCfg.GlowSize);
            _opacity = safeCfg.Opacity;
            _landingPulse = safeCfg.LandingPulse;
            _landingPulseOpacity = safeCfg.LandingPulseOpacity;
            _lastHead = start;

            float halfExtent = Math.Max(_headRadius, Math.Max(_cursorWidth, _cursorHeight) * 0.5f);
            float extraPad = string.Equals(_easing, "overshot", StringComparison.OrdinalIgnoreCase)
                ? 28f
                : 0f;
            float pulsePad = _landingPulse ? halfExtent + 28f : 0f;
            _bounds = ComputeSplineBoundingRect(_start, _control, _end, halfExtent + Math.Max(extraPad, pulsePad), _glowSize + _borderWidth);
            _isActive = true;
        }

        public void Stop()
        {
            _isActive = false;
        }

        public TrailFrame Sample(long nowMs)
        {
            if (!_isActive)
                return TrailFrame.Finished;

            long elapsed = nowMs - _startTimeMs;
            if (elapsed < 0)
                elapsed = 0;

            float t = (float)elapsed / (float)_durationMs;
            if (t >= 1f)
            {
                _isActive = false;
                _lastHead = _end;
                return TrailFrame.Finished;
            }

            float headT, tailT;
            EvaluateEasing(_easing, t, _chordDistance, out headT, out tailT);

            PointF2 head = EvalQuadBezier(_start, _control, _end, headT);
            PointF2 tail = EvalQuadBezier(_start, _control, _end, tailT);
            _lastHead = head;

            bool isSmear = string.Equals(_style, "smear", StringComparison.OrdinalIgnoreCase);

            // Soft ramp-in avoids harsh frame-0 flash; longer plateau in smear mode keeps elastic settle clearly readable
            float fadeIn = t < 0.05f ? (0.30f + 0.70f * (t / 0.05f)) : 1f;
            float fadeStart = isSmear ? 0.62f : 0.55f;
            float fadeOut = t <= fadeStart ? 1f : (1f - SmoothStep((t - fadeStart) / (1f - fadeStart)));
            float alpha = ClampFloat(_opacity * fadeIn * fadeOut, 0f, 1f);

            float baseRadius = Math.Max(1f, _headRadius * (1f - 0.30f * (t * t)));
            PointF2[] outline;
            PointF2[] smearHull = new PointF2[0];

            if (isSmear)
            {
                if (_isCurved)
                {
                    float blockRadius = Math.Max(2f, (_cursorWidth + _cursorHeight) * 0.25f);
                    outline = BuildCurvedRibbonPolygon(_start, _control, _end, tailT, headT, blockRadius);
                }
                else
                {
                    // Taper tail block gently as it catches up to the leading cursor block (Neovide / Kitty 4-corner smear)
                    float tailScale = ClampFloat(0.36f + 0.42f * t, 0.32f, 0.85f);
                    float tailW = Math.Max(3f, _cursorWidth * tailScale);
                    float tailH = Math.Max(4f, _cursorHeight * tailScale);
                    smearHull = BuildSmearHull(tail, head, _cursorWidth, _cursorHeight, tailW, tailH);
                    outline = SubdivideHullForOutline(smearHull, _cornerRadius);
                }
            }
            else
            {
                outline = BuildCurvedRibbonPolygon(_start, _control, _end, tailT, headT, baseRadius);
            }

            // Crisp arrival pulse radiating outward from the landing cursor block (hyprfocus / Ghostty cursor_warp)
            float landingRadius = 0f;
            float landingExpand = 0f;
            float landingAlpha = 0f;
            float pulseStart = isSmear ? 0.36f : 0.42f;
            if (_landingPulse && _landingPulseOpacity > 0.005f && t >= pulseStart)
            {
                float p = ClampFloat((t - pulseStart) / (1f - pulseStart), 0f, 1f);
                float pInv = 1f - p;
                float rEase = 1f - (pInv * pInv * pInv * pInv); // EaseOutQuart snap-out bloom

                if (isSmear)
                {
                    landingExpand = 2f + 22f * rEase;
                    landingRadius = Math.Max(_headRadius, Math.Max(_cursorWidth, _cursorHeight) * 0.5f) + landingExpand;
                }
                else
                {
                    landingRadius = _headRadius * (0.75f + 2.4f * rEase);
                    landingExpand = landingRadius - _headRadius;
                }

                float pulseIn = p < 0.14f ? (p / 0.14f) : 1f;
                float pulseOut = (float)Math.Pow(pInv, 1.5);
                landingAlpha = ClampFloat(_opacity * _landingPulseOpacity * pulseIn * pulseOut, 0f, 1f);
            }

            IntRect frameBounds = ComputeFrameBounds(
                outline,
                smearHull,
                head,
                tail,
                isSmear ? _cursorWidth * 0.5f : baseRadius,
                isSmear ? _cursorHeight * 0.5f : baseRadius,
                _glowSize + _borderWidth,
                _end,
                isSmear ? (_cursorWidth * 0.5f + landingExpand + 4f) : (landingRadius + 4f),
                isSmear ? (_cursorHeight * 0.5f + landingExpand + 4f) : (landingRadius + 4f),
                landingAlpha);

            return new TrailFrame(
                false,
                head,
                tail,
                alpha,
                baseRadius,
                outline,
                frameBounds,
                _end,
                landingRadius,
                landingAlpha,
                _style,
                _cursorWidth,
                _cursorHeight,
                smearHull,
                landingExpand,
                _isCurved);
        }

        public static float EvaluateCubicBezier(float t, float x1, float y1, float x2, float y2)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;

            float cx1 = ClampFloat(x1, 0f, 1f);
            float cx2 = ClampFloat(x2, 0f, 1f);

            float u = t;
            for (int i = 0; i < 6; i++)
            {
                float x = SampleBezierAxis(u, cx1, cx2) - t;
                if (Math.Abs(x) < 1e-5f)
                    break;
                float dx = SampleBezierAxisDeriv(u, cx1, cx2);
                if (Math.Abs(dx) < 1e-6f)
                    break;
                u = ClampFloat(u - x / dx, 0f, 1f);
            }

            float residual = SampleBezierAxis(u, cx1, cx2) - t;
            if (Math.Abs(residual) > 1e-4f)
            {
                float lo = 0f;
                float hi = 1f;
                u = t;
                for (int i = 0; i < 14; i++)
                {
                    float x = SampleBezierAxis(u, cx1, cx2);
                    if (Math.Abs(x - t) < 1e-5f)
                        break;
                    if (x < t) lo = u;
                    else hi = u;
                    u = 0.5f * (lo + hi);
                }
            }

            return SampleBezierAxis(u, y1, y2);
        }

        public static PointF2[] BuildSmearHull(
            PointF2 tailCenter,
            PointF2 headCenter,
            float headWidth,
            float headHeight,
            float tailWidth,
            float tailHeight)
        {
            float hw = Math.Max(1f, headWidth * 0.5f);
            float hh = Math.Max(1f, headHeight * 0.5f);
            float tw = Math.Max(1f, tailWidth * 0.5f);
            float th = Math.Max(1f, tailHeight * 0.5f);

            List<PointF2> pts = new List<PointF2>(8);
            pts.Add(new PointF2(headCenter.X - hw, headCenter.Y - hh));
            pts.Add(new PointF2(headCenter.X + hw, headCenter.Y - hh));
            pts.Add(new PointF2(headCenter.X + hw, headCenter.Y + hh));
            pts.Add(new PointF2(headCenter.X - hw, headCenter.Y + hh));
            pts.Add(new PointF2(tailCenter.X - tw, tailCenter.Y - th));
            pts.Add(new PointF2(tailCenter.X + tw, tailCenter.Y - th));
            pts.Add(new PointF2(tailCenter.X + tw, tailCenter.Y + th));
            pts.Add(new PointF2(tailCenter.X - tw, tailCenter.Y + th));

            // Andrew's Monotone Chain 2D Convex Hull — strictly convex, zero self-intersections at any angle
            pts.Sort(ComparePointsLex);

            List<PointF2> unique = new List<PointF2>(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                if (unique.Count == 0 ||
                    Math.Abs(pts[i].X - unique[unique.Count - 1].X) > 1e-3f ||
                    Math.Abs(pts[i].Y - unique[unique.Count - 1].Y) > 1e-3f)
                {
                    unique.Add(pts[i]);
                }
            }

            if (unique.Count < 3)
                return unique.ToArray();

            List<PointF2> lower = new List<PointF2>(unique.Count);
            for (int i = 0; i < unique.Count; i++)
            {
                PointF2 p = unique[i];
                while (lower.Count >= 2 && Cross(lower[lower.Count - 2], lower[lower.Count - 1], p) <= 1e-3f)
                {
                    lower.RemoveAt(lower.Count - 1);
                }
                lower.Add(p);
            }

            List<PointF2> upper = new List<PointF2>(unique.Count);
            for (int i = unique.Count - 1; i >= 0; i--)
            {
                PointF2 p = unique[i];
                while (upper.Count >= 2 && Cross(upper[upper.Count - 2], upper[upper.Count - 1], p) <= 1e-3f)
                {
                    upper.RemoveAt(upper.Count - 1);
                }
                upper.Add(p);
            }

            lower.RemoveAt(lower.Count - 1);
            upper.RemoveAt(upper.Count - 1);
            lower.AddRange(upper);
            return lower.ToArray();
        }

        private static PointF2[] SubdivideHullForOutline(PointF2[] hull, float cornerRadius)
        {
            if (hull == null || hull.Length < 3)
                return new PointF2[0];

            float r = Math.Max(0.5f, cornerRadius);
            PointF2[] rounded = new PointF2[hull.Length * 3];
            int idx = 0;
            int n = hull.Length;
            for (int i = 0; i < n; i++)
            {
                PointF2 prev = hull[(i - 1 + n) % n];
                PointF2 curr = hull[i];
                PointF2 next = hull[(i + 1) % n];

                float dPrev = PointF2.Distance(prev, curr);
                float dNext = PointF2.Distance(next, curr);
                float fillet = Math.Min(r, Math.Min(dPrev, dNext) * 0.40f);
                if (fillet < 0.25f)
                {
                    rounded[idx++] = curr;
                    rounded[idx++] = curr;
                    rounded[idx++] = curr;
                    continue;
                }

                PointF2 a = new PointF2(
                    curr.X + (prev.X - curr.X) * (fillet / dPrev),
                    curr.Y + (prev.Y - curr.Y) * (fillet / dPrev));
                PointF2 b = new PointF2(
                    curr.X + (next.X - curr.X) * (fillet / dNext),
                    curr.Y + (next.Y - curr.Y) * (fillet / dNext));
                PointF2 mid = EvalQuadBezier(a, curr, b, 0.5f);

                rounded[idx++] = a;
                rounded[idx++] = mid;
                rounded[idx++] = b;
            }
            return rounded;
        }

        public static IntRect ComputeBoundingRect(PointF2 start, PointF2 end, float headRadius, float glowSize)
        {
            int pad = (int)Math.Ceiling(Math.Max(0f, headRadius) + Math.Max(0f, glowSize) + 12f);
            int minX = (int)Math.Floor(Math.Min(start.X, end.X)) - pad;
            int minY = (int)Math.Floor(Math.Min(start.Y, end.Y)) - pad;
            int maxX = (int)Math.Ceiling(Math.Max(start.X, end.X)) + pad;
            int maxY = (int)Math.Ceiling(Math.Max(start.Y, end.Y)) + pad;

            int width = Math.Max(1, maxX - minX);
            int height = Math.Max(1, maxY - minY);
            return new IntRect(minX, minY, width, height);
        }

        public static GradientSpan ComputeGradientSpan(PointF2 tail, PointF2 head, float capRadius)
        {
            float dx = head.X - tail.X;
            float dy = head.Y - tail.Y;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy);
            float pad = Math.Max(0f, capRadius) + 1f;
            if (dist < 0.5f)
            {
                return new GradientSpan(new PointF2(head.X + pad, head.Y), 0.5f);
            }

            float ux = dx / dist;
            float uy = dy / dist;
            PointF2 extendedEnd = new PointF2(head.X + ux * pad, head.Y + uy * pad);
            float headStop = dist / (dist + pad);
            if (headStop < 0.05f) headStop = 0.05f;
            if (headStop > 0.99f) headStop = 0.99f;
            return new GradientSpan(extendedEnd, headStop);
        }

        public static PointF2[] BuildTaperedPolygon(PointF2 tail, PointF2 head, float headRadius)
        {
            PointF2 mid = Lerp(tail, head, 0.5f);
            return BuildCurvedRibbonPolygon(tail, mid, head, 0f, 1f, headRadius);
        }

        public static PointF2[] BuildCurvedRibbonPolygon(
            PointF2 p0,
            PointF2 p1,
            PointF2 p2,
            float tailU,
            float headU,
            float headRadius)
        {
            if (headRadius <= 0f || headU <= tailU + 0.0001f)
                return new PointF2[0];

            PointF2 tail = EvalQuadBezier(p0, p1, p2, tailU);
            PointF2 head = EvalQuadBezier(p0, p1, p2, headU);

            const int spineSteps = 14;
            const int capSteps = 12;

            PointF2[] spine = new PointF2[spineSteps + 1];
            PointF2[] tangents = new PointF2[spineSteps + 1];
            float arcLen = 0f;

            for (int i = 0; i <= spineSteps; i++)
            {
                float f = (float)i / (float)spineSteps;
                float u = tailU + (headU - tailU) * f;
                spine[i] = EvalQuadBezier(p0, p1, p2, u);
                if (i > 0)
                {
                    arcLen += PointF2.Distance(spine[i - 1], spine[i]);
                }

                PointF2 d = EvalQuadBezierDeriv(p0, p1, p2, u);
                float dLen = (float)Math.Sqrt(d.X * d.X + d.Y * d.Y);
                if (dLen > 1e-4f)
                {
                    tangents[i] = new PointF2(d.X / dLen, d.Y / dLen);
                }
                else
                {
                    tangents[i] = new PointF2(0f, 0f);
                }
            }

            if (arcLen < 0.5f)
                return new PointF2[0];

            float chordDx = head.X - tail.X;
            float chordDy = head.Y - tail.Y;
            float chordLen = (float)Math.Sqrt(chordDx * chordDx + chordDy * chordDy);
            PointF2 fallbackTan = chordLen > 1e-4f
                ? new PointF2(chordDx / chordLen, chordDy / chordLen)
                : new PointF2(1f, 0f);

            for (int i = 0; i <= spineSteps; i++)
            {
                if (tangents[i].X == 0f && tangents[i].Y == 0f)
                {
                    if (i > 0 && (tangents[i - 1].X != 0f || tangents[i - 1].Y != 0f))
                        tangents[i] = tangents[i - 1];
                    else
                        tangents[i] = fallbackTan;
                }
            }

            float stretch = Math.Min(1f, arcLen / Math.Max(1f, headRadius * 48f));
            float effectiveRadius = Math.Max(1f, headRadius * (1f - 0.14f * stretch));

            int sideCount = spineSteps - 1;
            int total = 1 + sideCount + (capSteps + 1) + sideCount;
            PointF2[] pts = new PointF2[total];
            int idx = 0;

            pts[idx++] = spine[0];

            for (int i = 1; i <= sideCount; i++)
            {
                float f = (float)i / (float)spineSteps;
                float r = effectiveRadius * (float)Math.Pow(f, 0.68);
                float nx = -tangents[i].Y;
                float ny = tangents[i].X;
                pts[idx++] = new PointF2(spine[i].X + nx * r, spine[i].Y + ny * r);
            }

            PointF2 headTan = tangents[spineSteps];
            float headNx = -headTan.Y;
            float headNy = headTan.X;
            float baseAngle = (float)Math.Atan2(headNy, headNx);
            for (int i = 0; i <= capSteps; i++)
            {
                float angle = baseAngle - (float)Math.PI * ((float)i / (float)capSteps);
                float px = spine[spineSteps].X + (float)Math.Cos(angle) * effectiveRadius;
                float py = spine[spineSteps].Y + (float)Math.Sin(angle) * effectiveRadius;
                pts[idx++] = new PointF2(px, py);
            }

            for (int i = sideCount; i >= 1; i--)
            {
                float f = (float)i / (float)spineSteps;
                float r = effectiveRadius * (float)Math.Pow(f, 0.68);
                float nx = -tangents[i].Y;
                float ny = tangents[i].X;
                pts[idx++] = new PointF2(spine[i].X - nx * r, spine[i].Y - ny * r);
            }

            return pts;
        }

        private PointF2? TryGetLiveHeadTangent(long nowMs)
        {
            if (!_isActive || _durationMs <= 0)
                return null;

            long elapsed = nowMs - _startTimeMs;
            if (elapsed <= 0 || elapsed >= _durationMs)
                return null;

            float t = (float)elapsed / (float)_durationMs;
            float headT, tailT;
            EvaluateEasing(_easing, t, _chordDistance, out headT, out tailT);
            PointF2 d = EvalQuadBezierDeriv(_start, _control, _end, headT);
            float len = (float)Math.Sqrt(d.X * d.X + d.Y * d.Y);
            if (len < 1e-3f)
                return null;

            return new PointF2(d.X / len, d.Y / len);
        }

        private static int ComputeEffectiveDurationMs(float distance, TrailConfig cfg)
        {
            int baseMs = cfg.DurationMs > 0 ? cfg.DurationMs : 220;
            if (!cfg.AdaptiveDuration)
                return baseMs;

            if (distance < 1f)
                return Math.Max(50, (int)Math.Round(baseMs * 0.65f));

            const float referenceDist = 1000f;
            float scale = (float)Math.Pow(distance / referenceDist, 0.35);
            scale = ClampFloat(scale, 0.65f, 1.38f);
            return Math.Max(50, (int)Math.Round(baseMs * scale));
        }

        private static void EvaluateEasing(string easing, float t, float chordDist, out float headT, out float tailT)
        {
            if (string.Equals(easing, "classic", StringComparison.OrdinalIgnoreCase))
            {
                float inv = 1f - t;
                headT = 1f - (inv * inv * inv * inv);
                tailT = t * t;
                return;
            }

            if (string.Equals(easing, "snappy", StringComparison.OrdinalIgnoreCase))
            {
                headT = EvaluateCubicBezier(t, 0.05f, 0.70f, 0.10f, 1.0f);
                tailT = EvaluateCubicBezier(t, 0.28f, 0.0f, 0.16f, 1.0f);
                return;
            }

            if (string.Equals(easing, "overshot", StringComparison.OrdinalIgnoreCase))
            {
                // Hyprland overshot (0.05, 0.90, 0.10, 1.10) with physical overshoot cap so cross-monitor jumps stay tight
                headT = EvaluateCubicBezier(t, 0.05f, 0.90f, 0.10f, 1.10f);
                if (headT > 1f && chordDist > 1f)
                {
                    float maxOverPx = Math.Min(24f, chordDist * 0.045f);
                    float maxHeadT = 1f + (maxOverPx / chordDist);
                    if (headT > maxHeadT)
                        headT = maxHeadT;
                }
                tailT = EvaluateCubicBezier(t, 0.40f, 0.0f, 0.22f, 1.0f);
                return;
            }

            // Default: "hyprland" — Hyprland official easeOutQuint head + Kitty/Neovide whip tail
            headT = EvaluateCubicBezier(t, 0.23f, 1.0f, 0.32f, 1.0f);
            tailT = EvaluateCubicBezier(t, 0.36f, 0.0f, 0.20f, 1.0f);
        }

        private static int ComparePointsLex(PointF2 a, PointF2 b)
        {
            int cmpX = a.X.CompareTo(b.X);
            if (cmpX != 0) return cmpX;
            return a.Y.CompareTo(b.Y);
        }

        private static float Cross(PointF2 o, PointF2 a, PointF2 b)
        {
            return (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        }

        private static IntRect ComputeSplineBoundingRect(
            PointF2 p0,
            PointF2 p1,
            PointF2 p2,
            float headExtent,
            float glowSize)
        {
            int pad = (int)Math.Ceiling(Math.Max(0f, headExtent) + Math.Max(0f, glowSize) + 12f);
            float minXf = Math.Min(p0.X, Math.Min(p1.X, p2.X));
            float minYf = Math.Min(p0.Y, Math.Min(p1.Y, p2.Y));
            float maxXf = Math.Max(p0.X, Math.Max(p1.X, p2.X));
            float maxYf = Math.Max(p0.Y, Math.Max(p1.Y, p2.Y));

            int minX = (int)Math.Floor(minXf) - pad;
            int minY = (int)Math.Floor(minYf) - pad;
            int maxX = (int)Math.Ceiling(maxXf) + pad;
            int maxY = (int)Math.Ceiling(maxYf) + pad;

            return new IntRect(minX, minY, Math.Max(1, maxX - minX), Math.Max(1, maxY - minY));
        }

        private static IntRect ComputeFrameBounds(
            PointF2[] outline,
            PointF2[] hull,
            PointF2 head,
            PointF2 tail,
            float halfW,
            float halfH,
            float glowAndBorder,
            PointF2 landingCenter,
            float landingHalfW,
            float landingHalfH,
            float landingAlpha)
        {
            float minX = Math.Min(head.X - halfW, tail.X - halfW);
            float minY = Math.Min(head.Y - halfH, tail.Y - halfH);
            float maxX = Math.Max(head.X + halfW, tail.X + halfW);
            float maxY = Math.Max(head.Y + halfH, tail.Y + halfH);

            if (outline != null)
            {
                for (int i = 0; i < outline.Length; i++)
                {
                    float x = outline[i].X;
                    float y = outline[i].Y;
                    if (x < minX) minX = x;
                    if (y < minY) minY = y;
                    if (x > maxX) maxX = x;
                    if (y > maxY) maxY = y;
                }
            }

            if (hull != null)
            {
                for (int i = 0; i < hull.Length; i++)
                {
                    float x = hull[i].X;
                    float y = hull[i].Y;
                    if (x < minX) minX = x;
                    if (y < minY) minY = y;
                    if (x > maxX) maxX = x;
                    if (y > maxY) maxY = y;
                }
            }

            if (landingAlpha > 0.005f && (landingHalfW > 0.5f || landingHalfH > 0.5f))
            {
                if (landingCenter.X - landingHalfW < minX) minX = landingCenter.X - landingHalfW;
                if (landingCenter.Y - landingHalfH < minY) minY = landingCenter.Y - landingHalfH;
                if (landingCenter.X + landingHalfW > maxX) maxX = landingCenter.X + landingHalfW;
                if (landingCenter.Y + landingHalfH > maxY) maxY = landingCenter.Y + landingHalfH;
            }

            int pad = (int)Math.Ceiling(Math.Max(0f, glowAndBorder) + 8f);
            int ix0 = (int)Math.Floor(minX) - pad;
            int iy0 = (int)Math.Floor(minY) - pad;
            int ix1 = (int)Math.Ceiling(maxX) + pad;
            int iy1 = (int)Math.Ceiling(maxY) + pad;

            return new IntRect(ix0, iy0, Math.Max(1, ix1 - ix0), Math.Max(1, iy1 - iy0));
        }

        private static float SampleBezierAxis(float u, float p1, float p2)
        {
            float a = 1f - 3f * p2 + 3f * p1;
            float b = 3f * p2 - 6f * p1;
            float c = 3f * p1;
            return ((a * u + b) * u + c) * u;
        }

        private static float SampleBezierAxisDeriv(float u, float p1, float p2)
        {
            float a = 1f - 3f * p2 + 3f * p1;
            float b = 3f * p2 - 6f * p1;
            float c = 3f * p1;
            return (3f * a * u + 2f * b) * u + c;
        }

        private static PointF2 EvalQuadBezier(PointF2 p0, PointF2 p1, PointF2 p2, float u)
        {
            float inv = 1f - u;
            float b0 = inv * inv;
            float b1 = 2f * inv * u;
            float b2 = u * u;
            return new PointF2(
                b0 * p0.X + b1 * p1.X + b2 * p2.X,
                b0 * p0.Y + b1 * p1.Y + b2 * p2.Y);
        }

        private static PointF2 EvalQuadBezierDeriv(PointF2 p0, PointF2 p1, PointF2 p2, float u)
        {
            float inv = 1f - u;
            return new PointF2(
                2f * inv * (p1.X - p0.X) + 2f * u * (p2.X - p1.X),
                2f * inv * (p1.Y - p0.Y) + 2f * u * (p2.Y - p1.Y));
        }

        private static float SmoothStep(float x)
        {
            float c = ClampFloat(x, 0f, 1f);
            return c * c * (3f - 2f * c);
        }

        private static float ClampFloat(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static PointF2 Lerp(PointF2 a, PointF2 b, float t)
        {
            return new PointF2(
                a.X + (b.X - a.X) * t,
                a.Y + (b.Y - a.Y) * t);
        }
    }
}
