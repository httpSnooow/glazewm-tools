using System;
using System.Collections.Generic;
using System.IO;

namespace GlazePowerMenu
{
    public enum PowerActionId
    {
        Lock,
        Sleep,
        Reboot,
        Shutdown,
        ExitWm
    }

    public enum MenuOutcomeKind
    {
        None,
        Close,
        Execute
    }

    public sealed class PowerActionItem
    {
        public PowerActionId Id { get; private set; }
        public string Label { get; private set; }
        public string ShortcutKey { get; private set; }
        public string AccentHex { get; private set; }
        public bool RequiresConfirmation { get; private set; }
        public string FileName { get; private set; }
        public string Arguments { get; private set; }

        public PowerActionItem(
            PowerActionId id,
            string label,
            string shortcutKey,
            string accentHex,
            bool requiresConfirmation,
            string fileName,
            string arguments)
        {
            Id = id;
            Label = label;
            ShortcutKey = shortcutKey;
            AccentHex = accentHex;
            RequiresConfirmation = requiresConfirmation;
            FileName = fileName;
            Arguments = arguments;
        }
    }

    public sealed class MenuOutcome
    {
        public static readonly MenuOutcome NoneOutcome = new MenuOutcome(MenuOutcomeKind.None, null);
        public static readonly MenuOutcome CloseOutcome = new MenuOutcome(MenuOutcomeKind.Close, null);

        public MenuOutcomeKind Kind { get; private set; }
        public PowerActionItem Action { get; private set; }

        private MenuOutcome(MenuOutcomeKind kind, PowerActionItem action)
        {
            Kind = kind;
            Action = action;
        }

        public static MenuOutcome Execute(PowerActionItem action)
        {
            return new MenuOutcome(MenuOutcomeKind.Execute, action);
        }
    }

    public struct CardBox
    {
        public int X;
        public int Y;
        public int Width;
        public int Height;

        public CardBox(int x, int y, int width, int height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public bool Contains(int px, int py)
        {
            return px >= X && px <= (X + Width) && py >= Y && py <= (Y + Height);
        }
    }

    public sealed class PowerMenuOptions
    {
        public bool DryRun { get; set; }
        public int AutoCloseMs { get; set; }

        public static PowerMenuOptions ParseArgs(string[] args)
        {
            PowerMenuOptions opts = new PowerMenuOptions();
            if (args == null)
                return opts;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.IsNullOrWhiteSpace(arg))
                    continue;

                if (string.Equals(arg, "--dry-run", StringComparison.OrdinalIgnoreCase))
                {
                    opts.DryRun = true;
                }
                else if (string.Equals(arg, "--auto-close-ms", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    int ms;
                    if (int.TryParse(args[++i], out ms) && ms > 0)
                        opts.AutoCloseMs = ms;
                }
            }

            return opts;
        }
    }

    public static class PowerMenuLayout
    {
        public static IList<CardBox> ComputeCardBoxes(int viewportWidth, int viewportHeight, int count)
        {
            List<CardBox> boxes = new List<CardBox>(Math.Max(0, count));
            if (count <= 0)
                return boxes;

            const int baseWidth = 144;
            const int baseHeight = 168;
            const int baseGap = 16;
            const int minMargin = 16;

            int gap = baseGap;
            int cardWidth = baseWidth;
            int cardHeight = baseHeight;

            int usableWidth = Math.Max(320, viewportWidth - (minMargin * 2));
            int totalNeeded = (cardWidth * count) + (gap * (count - 1));
            if (totalNeeded > usableWidth)
            {
                gap = 8;
                int rawWidth = (usableWidth - (gap * (count - 1))) / count;
                cardWidth = Math.Max(88, (rawWidth / 8) * 8);
                int scaledHeight = (int)Math.Round(cardWidth * ((double)baseHeight / baseWidth));
                cardHeight = Math.Max(96, (scaledHeight / 8) * 8);
            }

            int totalWidth = (cardWidth * count) + (gap * (count - 1));
            int startX = Math.Max(minMargin, (viewportWidth - totalWidth) / 2);
            int startY = Math.Max(minMargin, (viewportHeight - cardHeight) / 2);

            for (int i = 0; i < count; i++)
            {
                int x = startX + i * (cardWidth + gap);
                boxes.Add(new CardBox(x, startY, cardWidth, cardHeight));
            }

            return boxes;
        }
    }

    public sealed class PowerMenuController
    {
        private readonly List<PowerActionItem> _items;
        private int _selectedIndex;
        private PowerActionId? _pendingConfirmAction;

        public IList<PowerActionItem> Items
        {
            get { return _items; }
        }

        public int SelectedIndex
        {
            get { return _selectedIndex; }
        }

        public PowerActionId? PendingConfirmAction
        {
            get { return _pendingConfirmAction; }
        }

        public PowerMenuController()
            : this(PowerMenuTheme.Default())
        {
        }

        public PowerMenuController(PowerMenuTheme theme)
        {
            PowerMenuTheme t = theme ?? PowerMenuTheme.Default();
            string glazeCli = ResolveGlazeCliPath();
            _items = new List<PowerActionItem>
            {
                new PowerActionItem(
                    PowerActionId.Lock,
                    "Bloquear",
                    "L",
                    t.LockHex,
                    false,
                    "rundll32.exe",
                    "user32.dll,LockWorkStation"),
                new PowerActionItem(
                    PowerActionId.Sleep,
                    "Suspender",
                    "S",
                    t.SleepHex,
                    false,
                    "rundll32.exe",
                    "powrprof.dll,SetSuspendState 0,1,0"),
                new PowerActionItem(
                    PowerActionId.Reboot,
                    "Reiniciar",
                    "R",
                    t.RebootHex,
                    true,
                    "shutdown.exe",
                    "/r /t 0"),
                new PowerActionItem(
                    PowerActionId.Shutdown,
                    "Desligar",
                    "P",
                    t.ShutdownHex,
                    true,
                    "shutdown.exe",
                    "/s /t 0"),
                new PowerActionItem(
                    PowerActionId.ExitWm,
                    "Sair do WM",
                    "E",
                    t.ExitWmHex,
                    true,
                    glazeCli,
                    "command wm-exit")
            };
        }

        public void SelectIndex(int index)
        {
            if (index < 0 || index >= _items.Count)
                return;

            if (_selectedIndex != index)
            {
                _selectedIndex = index;
                if (_pendingConfirmAction.HasValue && _items[index].Id != _pendingConfirmAction.Value)
                    _pendingConfirmAction = null;
            }
        }

        public MenuOutcome HandleKey(string keyName)
        {
            if (string.IsNullOrWhiteSpace(keyName))
                return MenuOutcome.NoneOutcome;

            string key = keyName.Trim();

            if (string.Equals(key, "Escape", StringComparison.OrdinalIgnoreCase))
            {
                if (_pendingConfirmAction.HasValue)
                {
                    _pendingConfirmAction = null;
                    return MenuOutcome.NoneOutcome;
                }
                return MenuOutcome.CloseOutcome;
            }

            if (string.Equals(key, "Left", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(key, "ShiftTab", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(key, "H", StringComparison.OrdinalIgnoreCase))
            {
                MoveSelection(-1);
                return MenuOutcome.NoneOutcome;
            }

            if (string.Equals(key, "Right", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(key, "Tab", StringComparison.OrdinalIgnoreCase))
            {
                MoveSelection(1);
                return MenuOutcome.NoneOutcome;
            }

            if (string.Equals(key, "Enter", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(key, "Return", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(key, "Space", StringComparison.OrdinalIgnoreCase))
            {
                return ActivateIndex(_selectedIndex);
            }

            for (int i = 0; i < _items.Count; i++)
            {
                if (string.Equals(_items[i].ShortcutKey, key, StringComparison.OrdinalIgnoreCase))
                {
                    return ActivateIndex(i);
                }
            }

            return MenuOutcome.NoneOutcome;
        }

        public MenuOutcome HandleCardClick(int index)
        {
            if (index < 0 || index >= _items.Count)
                return MenuOutcome.NoneOutcome;

            return ActivateIndex(index);
        }

        private void MoveSelection(int delta)
        {
            if (_items.Count == 0)
                return;

            _selectedIndex = (_selectedIndex + delta + _items.Count) % _items.Count;
            _pendingConfirmAction = null;
        }

        private MenuOutcome ActivateIndex(int index)
        {
            if (index < 0 || index >= _items.Count)
                return MenuOutcome.NoneOutcome;

            _selectedIndex = index;
            PowerActionItem item = _items[index];

            if (!item.RequiresConfirmation)
            {
                _pendingConfirmAction = null;
                return MenuOutcome.Execute(item);
            }

            if (_pendingConfirmAction.HasValue && _pendingConfirmAction.Value == item.Id)
            {
                _pendingConfirmAction = null;
                return MenuOutcome.Execute(item);
            }

            _pendingConfirmAction = item.Id;
            return MenuOutcome.NoneOutcome;
        }

        private static string ResolveGlazeCliPath()
        {
            const string installed = @"C:\Program Files\glzr.io\GlazeWM\cli\glazewm.exe";
            return File.Exists(installed) ? installed : "glazewm.exe";
        }
    }
}
