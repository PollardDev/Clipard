using System.Collections.Generic;
using Clipard.Core.Models;

namespace Clipard.App
{
    /// <summary>Formats and captures global hotkey combos stored in UiSettings.</summary>
    public static class Hotkeys
    {
        public static string Format(int modifiers, int virtualKey)
        {
            var parts = new List<string>();
            if ((modifiers & UiSettings.HotkeyModControl) != 0) parts.Add("Ctrl");
            if ((modifiers & UiSettings.HotkeyModAlt) != 0) parts.Add("Alt");
            if ((modifiers & UiSettings.HotkeyModShift) != 0) parts.Add("Shift");
            if ((modifiers & UiSettings.HotkeyModWin) != 0) parts.Add("Win");
            parts.Add(KeyName(virtualKey));
            return string.Join("+", parts);
        }

        public static string KeyName(int virtualKey)
        {
            if (virtualKey >= 0x41 && virtualKey <= 0x5A) return ((char)virtualKey).ToString();
            if (virtualKey >= 0x30 && virtualKey <= 0x39) return ((char)virtualKey).ToString();
            if (virtualKey >= 0x60 && virtualKey <= 0x69) return "Num" + (virtualKey - 0x60);
            if (virtualKey >= 0x70 && virtualKey <= 0x87) return "F" + (virtualKey - 0x70 + 1);
            switch (virtualKey)
            {
                case 0x20: return "Space";
                case 0x2D: return "Insert";
                case 0x2E: return "Delete";
                case 0x24: return "Home";
                case 0x23: return "End";
                case 0x21: return "PgUp";
                case 0x22: return "PgDn";
                case 0x25: return "Left";
                case 0x26: return "Up";
                case 0x27: return "Right";
                case 0x28: return "Down";
                case 0xBA: return ";";
                case 0xBB: return "=";
                case 0xBC: return ",";
                case 0xBD: return "-";
                case 0xBE: return ".";
                case 0xBF: return "/";
                case 0xC0: return "`";
                case 0xDB: return "[";
                case 0xDC: return "\\";
                case 0xDD: return "]";
                case 0xDE: return "'";
                default: return "?";
            }
        }

        /// <summary>Live-capture name for one held key, keeping left/right modifiers apart (L-Alt, R-Ctrl...).</summary>
        public static string PreviewKeyName(int virtualKey)
        {
            switch (virtualKey)
            {
                case 0xA0: return "L-Shift";
                case 0xA1: return "R-Shift";
                case 0xA2: return "L-Ctrl";
                case 0xA3: return "R-Ctrl";
                case 0xA4: return "L-Alt";
                case 0xA5: return "R-Alt";
                case 0x10: return "Shift";
                case 0x11: return "Ctrl";
                case 0x12: return "Alt";
                case 0x5B:
                case 0x5C: return "Win";
                default: return KeyName(virtualKey);
            }
        }

        /// <summary>Uppercase, spaced form for pills: Ctrl+Alt+C becomes CTRL + ALT + C.</summary>
        public static string FormatSpaced(int modifiers, int virtualKey)
        {
            return Format(modifiers, virtualKey).ToUpperInvariant().Replace("+", " + ");
        }
    }
}
