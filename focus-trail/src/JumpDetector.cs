using System;
using System.Collections.Generic;

namespace FocusTrail
{
    public struct PointF2
    {
        public float X;
        public float Y;

        public PointF2(float x, float y)
        {
            X = x;
            Y = y;
        }

        public static float Distance(PointF2 a, PointF2 b)
        {
            float dx = b.X - a.X;
            float dy = b.Y - a.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }
    }

    public struct CursorSample
    {
        public long TimestampMs;
        public float X;
        public float Y;

        public CursorSample(long timestampMs, float x, float y)
        {
            TimestampMs = timestampMs;
            X = x;
            Y = y;
        }

        public PointF2 Point
        {
            get { return new PointF2(X, Y); }
        }
    }

    public sealed class FocusContainer
    {
        public string Id { get; private set; }
        public string Type { get; private set; }
        public float X { get; private set; }
        public float Y { get; private set; }
        public float Width { get; private set; }
        public float Height { get; private set; }
        public IntPtr Handle { get; private set; }
        public string ProcessName { get; private set; }

        public FocusContainer(string id, string type, float x, float y, float width, float height)
            : this(id, type, x, y, width, height, IntPtr.Zero, null)
        {
        }

        public FocusContainer(
            string id,
            string type,
            float x,
            float y,
            float width,
            float height,
            IntPtr handle,
            string processName)
        {
            Id = id;
            Type = type;
            X = x;
            Y = y;
            Width = width;
            Height = height;
            Handle = handle;
            ProcessName = processName;
        }

        public PointF2 Center
        {
            get { return new PointF2(X + Width * 0.5f, Y + Height * 0.5f); }
        }
    }

    public sealed class JumpDecision
    {
        public static readonly JumpDecision None = new JumpDecision(false, new PointF2(0f, 0f), new PointF2(0f, 0f));

        public bool ShouldTrigger { get; private set; }
        public PointF2 Start { get; private set; }
        public PointF2 End { get; private set; }

        private JumpDecision(bool shouldTrigger, PointF2 start, PointF2 end)
        {
            ShouldTrigger = shouldTrigger;
            Start = start;
            End = end;
        }

        public static JumpDecision Trigger(PointF2 start, PointF2 end)
        {
            return new JumpDecision(true, start, end);
        }
    }

    public sealed class JumpDetector
    {
        private readonly List<CursorSample> _samples = new List<CursorSample>(16);
        private float _minJumpDistance;
        private readonly float _centerTolerancePx;
        private readonly long _historyWindowMs;
        private string _lastFocusedId;

        public JumpDetector(float minJumpDistance, float centerTolerancePx = 36f, long historyWindowMs = 200)
        {
            _minJumpDistance = minJumpDistance;
            _centerTolerancePx = centerTolerancePx;
            _historyWindowMs = historyWindowMs;
        }

        public void UpdateMinJumpDistance(float minJumpDistance)
        {
            _minJumpDistance = minJumpDistance;
        }

        public bool IsNearContainerCenter(FocusContainer container, PointF2 cursor)
        {
            if (container == null)
                return false;
            return PointF2.Distance(cursor, container.Center) <= _centerTolerancePx;
        }

        public void RecordCursor(long timestampMs, float x, float y)
        {
            _samples.Add(new CursorSample(timestampMs, x, y));

            long cutoff = timestampMs - _historyWindowMs;
            while (_samples.Count > 1 && _samples[0].TimestampMs < cutoff)
            {
                _samples.RemoveAt(0);
            }

            if (_samples.Count > 32)
            {
                _samples.RemoveRange(0, _samples.Count - 32);
            }
        }

        public JumpDecision EvaluateFocusChange(
            FocusContainer container,
            PointF2 currentCursor,
            long nowMs,
            PointF2? activeAnimationHead)
        {
            return EvaluateFocusChange(container, currentCursor, nowMs, activeAnimationHead, true);
        }

        public JumpDecision EvaluateFocusChange(
            FocusContainer container,
            PointF2 currentCursor,
            long nowMs,
            PointF2? activeAnimationHead,
            bool commitIfNotNearCenter)
        {
            if (container == null || string.IsNullOrEmpty(container.Id))
                return JumpDecision.None;

            if (container.Width <= 0f || container.Height <= 0f)
                return JumpDecision.None;

            if (!string.Equals(container.Type, "window", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(container.Type, "workspace", StringComparison.OrdinalIgnoreCase))
            {
                return JumpDecision.None;
            }

            if (string.Equals(container.Id, _lastFocusedId, StringComparison.Ordinal))
                return JumpDecision.None;

            if (!IsNearContainerCenter(container, currentCursor))
            {
                if (commitIfNotNearCenter)
                    _lastFocusedId = container.Id;
                return JumpDecision.None;
            }

            _lastFocusedId = container.Id;

            if (_samples.Count == 0)
                return JumpDecision.None;

            long cutoff = nowMs - _historyWindowMs;
            PointF2 next = currentCursor;
            bool foundJump = false;
            PointF2 preJump = currentCursor;

            for (int i = _samples.Count - 1; i >= 0; i--)
            {
                CursorSample sample = _samples[i];
                bool isFallbackOldest = (i == _samples.Count - 1);
                if (sample.TimestampMs < cutoff && !isFallbackOldest)
                    break;

                PointF2 prev = sample.Point;
                if (PointF2.Distance(prev, next) >= _minJumpDistance)
                {
                    preJump = prev;
                    foundJump = true;
                    break;
                }
                next = prev;
            }

            if (!foundJump)
                return JumpDecision.None;

            PointF2 start = preJump;
            if (activeAnimationHead.HasValue &&
                PointF2.Distance(activeAnimationHead.Value, currentCursor) >= _minJumpDistance)
            {
                start = activeAnimationHead.Value;
            }

            if (PointF2.Distance(start, currentCursor) < _minJumpDistance)
                return JumpDecision.None;

            return JumpDecision.Trigger(start, currentCursor);
        }
    }
}
