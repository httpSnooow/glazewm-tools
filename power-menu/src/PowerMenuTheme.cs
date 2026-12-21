using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Web.Script.Serialization;

namespace GlazePowerMenu
{
    public sealed class PowerMenuTheme
    {
        public string BaseHex { get; private set; }
        public string SurfaceHex { get; private set; }
        public string OverlayHex { get; private set; }
        public string MutedHex { get; private set; }
        public string SubtleHex { get; private set; }
        public string TextHex { get; private set; }
        public string RoseHex { get; private set; }

        public string LockHex { get; private set; }
        public string SleepHex { get; private set; }
        public string RebootHex { get; private set; }
        public string ShutdownHex { get; private set; }
        public string ExitWmHex { get; private set; }

        public Color Base { get; private set; }
        public Color Surface { get; private set; }
        public Color Overlay { get; private set; }
        public Color Muted { get; private set; }
        public Color Subtle { get; private set; }
        public Color Text { get; private set; }
        public Color Rose { get; private set; }

        public static PowerMenuTheme Default()
        {
            PowerMenuTheme t = new PowerMenuTheme();
            t.BaseHex = "#0c0b0f";
            t.SurfaceHex = "#1a1720";
            t.OverlayHex = "#26222f";
            t.MutedHex = "#6e6a86";
            t.SubtleHex = "#908caa";
            t.TextHex = "#f8f2f5";
            t.RoseHex = "#bea3c7";
            t.LockHex = "#9ccfd8";
            t.SleepHex = "#c4a7e7";
            t.RebootHex = "#f6c177";
            t.ShutdownHex = "#eb6f92";
            t.ExitWmHex = "#bea3c7";
            t.RefreshColors();
            return t;
        }

        public static PowerMenuTheme LoadFromFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return Default();
            try
            {
                return LoadFromJson(File.ReadAllText(path));
            }
            catch
            {
                return Default();
            }
        }

        public static PowerMenuTheme LoadFromJson(string json)
        {
            PowerMenuTheme t = Default();
            if (string.IsNullOrWhiteSpace(json))
                return t;
            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> map = serializer.Deserialize<Dictionary<string, object>>(json);
                if (map == null)
                    return t;

                t.BaseHex = PickHex(map, "base", t.BaseHex);
                t.SurfaceHex = PickHex(map, "surface", t.SurfaceHex);
                t.OverlayHex = PickHex(map, "overlay", t.OverlayHex);
                t.MutedHex = PickHex(map, "muted", t.MutedHex);
                t.SubtleHex = PickHex(map, "subtle", t.SubtleHex);
                t.TextHex = PickHex(map, "text", t.TextHex);
                t.RoseHex = PickHex(map, "accent", PickHex(map, "rose", t.RoseHex));
                t.LockHex = PickHex(map, "lock", t.LockHex);
                t.SleepHex = PickHex(map, "sleep", t.SleepHex);
                t.RebootHex = PickHex(map, "reboot", t.RebootHex);
                t.ShutdownHex = PickHex(map, "shutdown", t.ShutdownHex);
                t.ExitWmHex = PickHex(map, "exitWm", t.ExitWmHex);
                t.RefreshColors();
                return t;
            }
            catch
            {
                return Default();
            }
        }

        private void RefreshColors()
        {
            Base = ColorTranslator.FromHtml(BaseHex);
            Surface = ColorTranslator.FromHtml(SurfaceHex);
            Overlay = ColorTranslator.FromHtml(OverlayHex);
            Muted = ColorTranslator.FromHtml(MutedHex);
            Subtle = ColorTranslator.FromHtml(SubtleHex);
            Text = ColorTranslator.FromHtml(TextHex);
            Rose = ColorTranslator.FromHtml(RoseHex);
        }

        private static string PickHex(Dictionary<string, object> map, string key, string fallback)
        {
            object raw;
            if (!map.TryGetValue(key, out raw) || !(raw is string))
                return fallback;
            string s = ((string)raw).Trim();
            if (s.Length != 7 || s[0] != '#')
                return fallback;
            for (int i = 1; i < 7; i++)
            {
                char c = s[i];
                bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!isHex)
                    return fallback;
            }
            return s.ToLowerInvariant();
        }
    }
}
