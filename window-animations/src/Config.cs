using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;

namespace GlazeWindowAnimations
{
    public enum MoveDirection
    {
        Left = 1,
        Right = 2,
        Up = 3,
        Down = 4
    }

    public enum StretchMode
    {
        Halftone = 0,
        Fast = 1
    }

    public enum ResizeMode
    {
        Crop = 0,
        Stretch = 1
    }

    public sealed class AnimationConfig
    {
        public int DurationMs { get; set; }
        public double BezierX1 { get; set; }
        public double BezierY1 { get; set; }
        public double BezierX2 { get; set; }
        public double BezierY2 { get; set; }
        public int TriggerThresholdPx { get; set; }
        public bool RoundedCorners { get; set; }
        public int CornerRadiusPx { get; set; }
        public bool UseVsync { get; set; }
        public int FallbackFps { get; set; }
        public int HandoffDelayFrames { get; set; }
        public StretchMode StretchMode { get; set; }
        public ResizeMode ResizeMode { get; set; }
        public bool FocusedOnTop { get; set; }
        public bool BorderEnabled { get; set; }
        public int BorderWidthPx { get; set; }
        public uint ActiveBorderStartArgb { get; set; }
        public uint ActiveBorderEndArgb { get; set; }
        public uint InactiveBorderArgb { get; set; }
        public bool HideTackyBorders { get; set; }
        public string IpcUri { get; set; }
        public HashSet<string> SkipProcesses { get; set; }
        public Dictionary<string, double> ProcessOpacity { get; set; }

        public double GetProcessOpacity(string processName)
        {
            if (string.IsNullOrWhiteSpace(processName) || ProcessOpacity == null)
                return 1.0;

            double val;
            if (ProcessOpacity.TryGetValue(processName.Trim(), out val))
                return ClampDouble(val, 0.15, 1.0);

            return 1.0;
        }

        public static AnimationConfig CreateDefault()
        {
            Dictionary<string, double> defaultOpacity = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            defaultOpacity["wezterm-gui"] = 0.70;

            return new AnimationConfig
            {
                DurationMs = 180,
                BezierX1 = 0.05,
                BezierY1 = 0.90,
                BezierX2 = 0.10,
                BezierY2 = 1.05,
                TriggerThresholdPx = 10,
                RoundedCorners = true,
                CornerRadiusPx = 8,
                UseVsync = true,
                FallbackFps = 144,
                HandoffDelayFrames = 2,
                StretchMode = StretchMode.Halftone,
                ResizeMode = ResizeMode.Crop,
                FocusedOnTop = true,
                BorderEnabled = true,
                BorderWidthPx = 3,
                ActiveBorderStartArgb = 0xFF0E5A6Cu,
                ActiveBorderEndArgb = 0xFF1132AAu,
                InactiveBorderArgb = 0x881B313Cu,
                HideTackyBorders = true,
                IpcUri = "ws://127.0.0.1:6123",
                SkipProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                ProcessOpacity = defaultOpacity
            };
        }

        public static AnimationConfig LoadFromFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return CreateDefault();

            try
            {
                string json = File.ReadAllText(path);
                return LoadFromJson(json);
            }
            catch
            {
                return CreateDefault();
            }
        }

        public static AnimationConfig LoadFromJson(string json)
        {
            AnimationConfig cfg = CreateDefault();
            if (string.IsNullOrWhiteSpace(json))
                return cfg;

            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> root = serializer.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null)
                    return cfg;

                int intVal;
                bool boolVal;
                string strVal;

                if (TryGetInt(root, "durationMs", out intVal))
                    cfg.DurationMs = ClampInt(intVal, 40, 1000);

                if (TryGetInt(root, "triggerThresholdPx", out intVal))
                    cfg.TriggerThresholdPx = ClampInt(intVal, 0, 200);

                if (TryGetBool(root, "roundedCorners", out boolVal))
                    cfg.RoundedCorners = boolVal;

                if (TryGetInt(root, "cornerRadiusPx", out intVal))
                    cfg.CornerRadiusPx = ClampInt(intVal, 0, 32);

                if (TryGetBool(root, "useVsync", out boolVal))
                    cfg.UseVsync = boolVal;

                if (TryGetInt(root, "fallbackFps", out intVal))
                    cfg.FallbackFps = ClampInt(intVal, 30, 360);

                if (TryGetInt(root, "handoffDelayFrames", out intVal))
                    cfg.HandoffDelayFrames = ClampInt(intVal, 0, 10);

                if (TryGetBool(root, "focusedOnTop", out boolVal))
                    cfg.FocusedOnTop = boolVal;

                if (TryGetBool(root, "hideTackyBorders", out boolVal))
                    cfg.HideTackyBorders = boolVal;

                object borderObj;
                if (TryGetValueIgnoreCase(root, "border", out borderObj))
                {
                    Dictionary<string, object> bDict = borderObj as Dictionary<string, object>;
                    if (bDict != null)
                    {
                        bool bEnabled;
                        if (TryGetBool(bDict, "enabled", out bEnabled))
                            cfg.BorderEnabled = bEnabled;

                        int bWidth;
                        if (TryGetInt(bDict, "widthPx", out bWidth))
                            cfg.BorderWidthPx = ClampInt(bWidth, 0, 12);

                        string inactiveHex;
                        uint parsedColor;
                        if (TryGetString(bDict, "inactiveColor", out inactiveHex) && TryParseRgbaHex(inactiveHex, out parsedColor))
                            cfg.InactiveBorderArgb = parsedColor;

                        object activeColorsObj;
                        if (TryGetValueIgnoreCase(bDict, "activeColors", out activeColorsObj))
                        {
                            object[] cols = activeColorsObj as object[];
                            if (cols != null && cols.Length >= 1)
                            {
                                uint c0;
                                if (cols[0] is string && TryParseRgbaHex((string)cols[0], out c0))
                                {
                                    cfg.ActiveBorderStartArgb = c0;
                                    cfg.ActiveBorderEndArgb = c0;
                                }
                                uint c1;
                                if (cols.Length >= 2 && cols[1] is string && TryParseRgbaHex((string)cols[1], out c1))
                                {
                                    cfg.ActiveBorderEndArgb = c1;
                                }
                            }
                        }
                    }
                }

                if (TryGetString(root, "ipcUri", out strVal) && !string.IsNullOrWhiteSpace(strVal))
                    cfg.IpcUri = strVal.Trim();

                if (TryGetString(root, "stretchMode", out strVal))
                {
                    if (string.Equals(strVal.Trim(), "fast", StringComparison.OrdinalIgnoreCase))
                        cfg.StretchMode = StretchMode.Fast;
                    else
                        cfg.StretchMode = StretchMode.Halftone;
                }

                if (TryGetString(root, "resizeMode", out strVal))
                {
                    if (string.Equals(strVal.Trim(), "stretch", StringComparison.OrdinalIgnoreCase))
                        cfg.ResizeMode = ResizeMode.Stretch;
                    else
                        cfg.ResizeMode = ResizeMode.Crop;
                }

                object opacityObj;
                if (TryGetValueIgnoreCase(root, "processOpacity", out opacityObj))
                {
                    Dictionary<string, object> opDict = opacityObj as Dictionary<string, object>;
                    if (opDict != null)
                    {
                        foreach (KeyValuePair<string, object> kv in opDict)
                        {
                            double opVal;
                            if (!string.IsNullOrWhiteSpace(kv.Key) && TryToDouble(kv.Value, out opVal))
                            {
                                cfg.ProcessOpacity[kv.Key.Trim()] = ClampDouble(opVal, 0.15, 1.0);
                            }
                        }
                    }
                }

                object bezierObj;
                if (TryGetValueIgnoreCase(root, "bezier", out bezierObj))
                {
                    object[] arr = bezierObj as object[];
                    if (arr != null && arr.Length == 4)
                    {
                        double x1, y1, x2, y2;
                        if (TryToDouble(arr[0], out x1) &&
                            TryToDouble(arr[1], out y1) &&
                            TryToDouble(arr[2], out x2) &&
                            TryToDouble(arr[3], out y2))
                        {
                            cfg.BezierX1 = ClampDouble(x1, 0.0, 1.0);
                            cfg.BezierY1 = ClampDouble(y1, -1.0, 2.0);
                            cfg.BezierX2 = ClampDouble(x2, 0.0, 1.0);
                            cfg.BezierY2 = ClampDouble(y2, -1.0, 2.0);
                        }
                    }
                }

                object skipObj;
                if (TryGetValueIgnoreCase(root, "skipProcesses", out skipObj))
                {
                    IEnumerable items = skipObj as IEnumerable;
                    if (items != null && !(skipObj is string))
                    {
                        foreach (object item in items)
                        {
                            string proc = item as string;
                            if (!string.IsNullOrWhiteSpace(proc))
                                cfg.SkipProcesses.Add(proc.Trim());
                        }
                    }
                }
            }
            catch
            {
                return CreateDefault();
            }

            return cfg;
        }

        private static bool TryGetValueIgnoreCase(Dictionary<string, object> dict, string key, out object value)
        {
            if (dict.TryGetValue(key, out value))
                return true;

            foreach (KeyValuePair<string, object> kv in dict)
            {
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    value = kv.Value;
                    return true;
                }
            }

            value = null;
            return false;
        }

        private static bool TryGetInt(Dictionary<string, object> dict, string key, out int result)
        {
            result = 0;
            object raw;
            if (!TryGetValueIgnoreCase(dict, key, out raw) || raw == null)
                return false;

            double d;
            if (!TryToDouble(raw, out d))
                return false;

            result = (int)Math.Round(d, MidpointRounding.AwayFromZero);
            return true;
        }

        private static bool TryGetBool(Dictionary<string, object> dict, string key, out bool result)
        {
            result = false;
            object raw;
            if (!TryGetValueIgnoreCase(dict, key, out raw) || raw == null)
                return false;

            if (raw is bool)
            {
                result = (bool)raw;
                return true;
            }

            string s = raw as string;
            if (s != null)
                return bool.TryParse(s, out result);

            return false;
        }

        private static bool TryGetString(Dictionary<string, object> dict, string key, out string result)
        {
            result = null;
            object raw;
            if (!TryGetValueIgnoreCase(dict, key, out raw) || raw == null)
                return false;

            result = raw as string;
            return result != null;
        }

        private static bool TryToDouble(object raw, out double result)
        {
            result = 0.0;
            if (raw == null)
                return false;

            try
            {
                if (raw is double)
                {
                    result = (double)raw;
                }
                else if (raw is float)
                {
                    result = (float)raw;
                }
                else if (raw is int)
                {
                    result = (int)raw;
                }
                else if (raw is long)
                {
                    result = (long)raw;
                }
                else if (raw is decimal)
                {
                    result = (double)(decimal)raw;
                }
                else
                {
                    string s = Convert.ToString(raw, CultureInfo.InvariantCulture);
                    if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out result))
                        return false;
                }

                return !double.IsNaN(result) && !double.IsInfinity(result);
            }
            catch
            {
                return false;
            }
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static double ClampDouble(double value, double min, double max)
        {
            if (double.IsNaN(value)) return min;
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        // Parses #RRGGBB or #RRGGBBAA (CSS/tacky-borders RGBA hex) into 0xAARRGGBB.
        public static bool TryParseRgbaHex(string hex, out uint argb)
        {
            argb = 0;
            if (string.IsNullOrWhiteSpace(hex))
                return false;

            string s = hex.Trim();
            if (s.StartsWith("#"))
                s = s.Substring(1);

            if (s.Length == 6)
            {
                uint rgb;
                if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb))
                    return false;
                argb = 0xFF000000u | rgb;
                return true;
            }
            if (s.Length == 8)
            {
                uint rgba;
                if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgba))
                    return false;
                uint r = (rgba >> 24) & 0xFFu;
                uint g = (rgba >> 16) & 0xFFu;
                uint b = (rgba >> 8) & 0xFFu;
                uint a = rgba & 0xFFu;
                argb = (a << 24) | (r << 16) | (g << 8) | b;
                return true;
            }
            return false;
        }
    }

    public sealed class CliOptions
    {
        public bool DaemonMode { get; set; }
        public bool DemoMode { get; set; }
        public bool StopMode { get; set; }
        public bool RestoreMode { get; set; }
        public MoveDirection? Direction { get; set; }
        public string ConfigPath { get; set; }
        public string IpcUriOverride { get; set; }

        public static CliOptions ParseArgs(string[] args, string defaultConfigPath)
        {
            CliOptions opts = new CliOptions
            {
                DaemonMode = true,
                DemoMode = false,
                StopMode = false,
                RestoreMode = false,
                Direction = null,
                ConfigPath = defaultConfigPath,
                IpcUriOverride = null
            };

            if (args == null || args.Length == 0)
                return opts;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.IsNullOrWhiteSpace(arg))
                    continue;

                MoveDirection parsedDir;
                if (string.Equals(arg, "--daemon", StringComparison.OrdinalIgnoreCase))
                {
                    opts.DaemonMode = true;
                }
                else if (string.Equals(arg, "--demo", StringComparison.OrdinalIgnoreCase))
                {
                    opts.DemoMode = true;
                    opts.DaemonMode = false;
                }
                else if (string.Equals(arg, "--stop", StringComparison.OrdinalIgnoreCase))
                {
                    opts.StopMode = true;
                    opts.DaemonMode = false;
                }
                else if (string.Equals(arg, "--restore", StringComparison.OrdinalIgnoreCase))
                {
                    opts.RestoreMode = true;
                    opts.DaemonMode = false;
                }
                else if (string.Equals(arg, "--config", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string val = args[++i];
                    if (!string.IsNullOrWhiteSpace(val))
                        opts.ConfigPath = val.Trim();
                }
                else if (string.Equals(arg, "--uri", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string val = args[++i];
                    if (!string.IsNullOrWhiteSpace(val))
                        opts.IpcUriOverride = val.Trim();
                }
                else if (TryParseDirection(arg, out parsedDir))
                {
                    opts.Direction = parsedDir;
                    opts.DaemonMode = false;
                }
            }

            return opts;
        }

        public static bool TryParseDirection(string value, out MoveDirection direction)
        {
            direction = MoveDirection.Left;
            if (string.IsNullOrWhiteSpace(value))
                return false;

            string trimmed = value.Trim();
            if (string.Equals(trimmed, "left", StringComparison.OrdinalIgnoreCase))
            {
                direction = MoveDirection.Left;
                return true;
            }
            if (string.Equals(trimmed, "right", StringComparison.OrdinalIgnoreCase))
            {
                direction = MoveDirection.Right;
                return true;
            }
            if (string.Equals(trimmed, "up", StringComparison.OrdinalIgnoreCase))
            {
                direction = MoveDirection.Up;
                return true;
            }
            if (string.Equals(trimmed, "down", StringComparison.OrdinalIgnoreCase))
            {
                direction = MoveDirection.Down;
                return true;
            }

            return false;
        }

        public static string DirectionToCliArg(MoveDirection direction)
        {
            switch (direction)
            {
                case MoveDirection.Left: return "left";
                case MoveDirection.Right: return "right";
                case MoveDirection.Up: return "up";
                case MoveDirection.Down: return "down";
                default: return "left";
            }
        }
    }
}
