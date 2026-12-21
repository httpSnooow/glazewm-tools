using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;

namespace FocusTrail
{
    public sealed class TrailConfig
    {
        public string Mode { get; set; }
        public Color Color { get; set; }
        public Color CoreColor { get; set; }
        public Color OutlineColor { get; set; }
        public float OutlineOpacity { get; set; }
        public int DurationMs { get; set; }
        public float HeadRadius { get; set; }
        public float GlowSize { get; set; }
        public float Opacity { get; set; }
        public float MinJumpDistance { get; set; }
        public int Fps { get; set; }
        public string IpcUri { get; set; }
        public string Easing { get; set; }
        public bool AdaptiveDuration { get; set; }
        public bool Vsync { get; set; }
        public bool LandingPulse { get; set; }
        public float LandingPulseOpacity { get; set; }
        public float CurveStrength { get; set; }
        public string Style { get; set; }
        public float CursorWidth { get; set; }
        public float CursorHeight { get; set; }
        public float CornerRadius { get; set; }
        public float BorderWidth { get; set; }
        public Color PulseColor { get; set; }
        public Color GlintColor { get; set; }

        public static TrailConfig CreateDefault()
        {
            return new TrailConfig
            {
                Mode = "action",
                Color = Color.FromArgb(0x0B, 0x0B, 0x0B),
                CoreColor = Color.FromArgb(0x0B, 0x0B, 0x0B),
                OutlineColor = Color.FromArgb(0xFF, 0xFF, 0xFF),
                OutlineOpacity = 0.16f,
                DurationMs = 170,
                HeadRadius = 3.5f,
                GlowSize = 0f,
                Opacity = 0.88f,
                MinJumpDistance = 80f,
                Fps = 60,
                IpcUri = "ws://127.0.0.1:6123",
                Easing = "hyprland",
                AdaptiveDuration = true,
                Vsync = true,
                LandingPulse = true,
                LandingPulseOpacity = 0.32f,
                CurveStrength = 0.30f,
                Style = "smear",
                CursorWidth = 11f,
                CursorHeight = 22f,
                CornerRadius = 3.0f,
                BorderWidth = 1.75f,
                PulseColor = Color.Empty,
                GlintColor = Color.FromArgb(0xF8, 0xF2, 0xF5)
            };
        }

        public static TrailConfig LoadFromFile(string path)
        {
            TrailConfig cfg;
            if (TryLoadFromFile(path, out cfg))
                return cfg;
            return CreateDefault();
        }

        public static bool TryLoadFromFile(string path, out TrailConfig config)
        {
            config = CreateDefault();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return false;

            try
            {
                string json = File.ReadAllText(path);
                return TryLoadFromJson(json, out config);
            }
            catch
            {
                return false;
            }
        }

        public static TrailConfig LoadFromJson(string json)
        {
            TrailConfig cfg;
            TryLoadFromJson(json, out cfg);
            return cfg;
        }

        public static bool TryLoadFromJson(string json, out TrailConfig cfg)
        {
            cfg = CreateDefault();
            if (string.IsNullOrWhiteSpace(json))
                return false;

            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> map = serializer.Deserialize<Dictionary<string, object>>(json);
                if (map == null)
                    return false;

                string mode = GetString(map, "mode");
                if (!string.IsNullOrWhiteSpace(mode))
                {
                    string m = mode.Trim().ToLowerInvariant();
                    if (m == "action" || m == "cursor")
                        cfg.Mode = m;
                }

                Color parsedColor;
                string colorHex = GetString(map, "color");
                if (TryParseHexColor(colorHex, out parsedColor))
                    cfg.Color = parsedColor;

                Color parsedCore;
                string coreHex = GetString(map, "coreColor");
                if (TryParseHexColor(coreHex, out parsedCore))
                    cfg.CoreColor = parsedCore;

                Color parsedOutline;
                string outlineHex = GetString(map, "outlineColor");
                if (TryParseHexColor(outlineHex, out parsedOutline))
                    cfg.OutlineColor = parsedOutline;

                float outlineOpacity;
                if (TryGetFloat(map, "outlineOpacity", out outlineOpacity))
                    cfg.OutlineOpacity = ClampFloat(outlineOpacity, 0f, 1.0f);

                int duration;
                if (TryGetInt(map, "durationMs", 50, 2000, out duration))
                    cfg.DurationMs = duration;

                float headRadius;
                if (TryGetFloat(map, "headRadius", out headRadius))
                    cfg.HeadRadius = ClampFloat(headRadius, 1f, 40f);

                float glowSize;
                if (TryGetFloat(map, "glowSize", out glowSize))
                    cfg.GlowSize = ClampFloat(glowSize, 0f, 80f);

                float opacity;
                if (TryGetFloat(map, "opacity", out opacity))
                    cfg.Opacity = ClampFloat(opacity, 0.05f, 1.0f);

                float minJump;
                if (TryGetFloat(map, "minJumpDistance", out minJump))
                    cfg.MinJumpDistance = ClampFloat(minJump, 1f, 2000f);

                int fps;
                if (TryGetInt(map, "fps", 15, 240, out fps))
                    cfg.Fps = fps;

                string ipcUri = GetString(map, "ipcUri");
                Uri validUri;
                if (!string.IsNullOrWhiteSpace(ipcUri) &&
                    Uri.TryCreate(ipcUri.Trim(), UriKind.Absolute, out validUri) &&
                    (validUri.Scheme == "ws" || validUri.Scheme == "wss"))
                {
                    cfg.IpcUri = validUri.ToString().TrimEnd('/');
                }

                string easing = GetString(map, "easing");
                if (!string.IsNullOrWhiteSpace(easing))
                {
                    string e = easing.Trim().ToLowerInvariant();
                    if (e == "hyprland" || e == "snappy" || e == "overshot" || e == "classic")
                        cfg.Easing = e;
                }

                bool adaptiveDuration;
                if (TryGetBool(map, "adaptiveDuration", out adaptiveDuration))
                    cfg.AdaptiveDuration = adaptiveDuration;

                bool vsync;
                if (TryGetBool(map, "vsync", out vsync))
                    cfg.Vsync = vsync;

                bool landingPulse;
                if (TryGetBool(map, "landingPulse", out landingPulse))
                    cfg.LandingPulse = landingPulse;

                float landingPulseOpacity;
                if (TryGetFloat(map, "landingPulseOpacity", out landingPulseOpacity))
                    cfg.LandingPulseOpacity = ClampFloat(landingPulseOpacity, 0f, 1.0f);

                float curveStrength;
                if (TryGetFloat(map, "curveStrength", out curveStrength))
                    cfg.CurveStrength = ClampFloat(curveStrength, 0f, 0.8f);

                string style = GetString(map, "style");
                if (!string.IsNullOrWhiteSpace(style))
                {
                    string s = style.Trim().ToLowerInvariant();
                    if (s == "smear" || s == "comet")
                        cfg.Style = s;
                }

                float cursorWidth;
                if (TryGetFloat(map, "cursorWidth", out cursorWidth))
                    cfg.CursorWidth = ClampFloat(cursorWidth, 4f, 60f);

                float cursorHeight;
                if (TryGetFloat(map, "cursorHeight", out cursorHeight))
                    cfg.CursorHeight = ClampFloat(cursorHeight, 4f, 100f);

                float cornerRadius;
                if (TryGetFloat(map, "cornerRadius", out cornerRadius))
                    cfg.CornerRadius = ClampFloat(cornerRadius, 0f, 24f);

                float borderWidth;
                if (TryGetFloat(map, "borderWidth", out borderWidth))
                    cfg.BorderWidth = ClampFloat(borderWidth, 0.5f, 6f);

                Color parsedPulse;
                string pulseHex = GetString(map, "pulseColor");
                if (TryParseHexColor(pulseHex, out parsedPulse))
                    cfg.PulseColor = parsedPulse;

                Color parsedGlint;
                string glintHex = GetString(map, "glintColor");
                if (TryParseHexColor(glintHex, out parsedGlint))
                    cfg.GlintColor = parsedGlint;

                return true;
            }
            catch
            {
                cfg = CreateDefault();
                return false;
            }
        }

        public static bool TryParseHexColor(string hex, out Color color)
        {
            color = Color.Empty;
            if (string.IsNullOrWhiteSpace(hex))
                return false;

            string cleaned = hex.Trim();
            if (cleaned.StartsWith("#"))
                cleaned = cleaned.Substring(1);

            if (cleaned.Length != 6)
                return false;

            int r, g, b;
            if (!int.TryParse(cleaned.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r))
                return false;
            if (!int.TryParse(cleaned.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g))
                return false;
            if (!int.TryParse(cleaned.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
                return false;

            color = Color.FromArgb(r, g, b);
            return true;
        }

        private static bool TryGetBool(Dictionary<string, object> map, string key, out bool result)
        {
            result = false;
            object value;
            if (map.TryGetValue(key, out value) && value is bool)
            {
                result = (bool)value;
                return true;
            }
            return false;
        }

        private static string GetString(Dictionary<string, object> map, string key)
        {
            object value;
            if (map.TryGetValue(key, out value) && value is string)
                return (string)value;
            return null;
        }

        private static bool TryGetInt(Dictionary<string, object> map, string key, int min, int max, out int result)
        {
            result = 0;
            object value;
            if (!map.TryGetValue(key, out value) || value == null || value is bool)
                return false;

            try
            {
                double num = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(num) || double.IsInfinity(num))
                    return false;
                if (num <= min) { result = min; return true; }
                if (num >= max) { result = max; return true; }
                result = (int)Math.Round(num);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryGetFloat(Dictionary<string, object> map, string key, out float result)
        {
            result = 0f;
            object value;
            if (!map.TryGetValue(key, out value) || value == null || value is bool)
                return false;

            try
            {
                double num = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(num) || double.IsInfinity(num))
                    return false;
                result = (float)num;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static float ClampFloat(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
