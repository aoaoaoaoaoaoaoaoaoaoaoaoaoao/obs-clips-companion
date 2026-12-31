using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ObsClipsCompanion
{
    public static class HotkeyHelper
    {
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_NOREPEAT = 0x4000;
        public const int PROBE_HOTKEY_ID = 0x5199;

        [DllImport("user32.dll")]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public static bool TryParse(string hotkey, out uint modifiers, out uint vk)
        {
            modifiers = MOD_NOREPEAT;
            vk = 0;
            if (string.IsNullOrWhiteSpace(hotkey)) return false;

            string[] parts = hotkey.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string raw in parts)
            {
                string p = raw.Trim();
                if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || p.Equals("Control", StringComparison.OrdinalIgnoreCase))
                    modifiers |= MOD_CONTROL;
                else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                    modifiers |= MOD_ALT;
                else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                    modifiers |= MOD_SHIFT;
                else
                {
                    Keys key;
                    if (Enum.TryParse(p, true, out key) && key != Keys.None)
                        vk = (uint)key;
                    else
                        return false;
                }
            }
            return vk != 0;
        }

        public static string Format(bool ctrl, bool alt, bool shift, Keys key)
        {
            var parts = new List<string>();
            if (ctrl) parts.Add("Ctrl");
            if (alt) parts.Add("Alt");
            if (shift) parts.Add("Shift");
            parts.Add(key.ToString());
            return string.Join("+", parts);
        }

        public static bool IsAvailable(string hotkey, string currentOwnedHotkey, IntPtr probeHandle)
        {
            if (string.IsNullOrWhiteSpace(hotkey) || hotkey.Equals("None", StringComparison.OrdinalIgnoreCase))
                return true;
            // If unchanged from the hotkey our own app already holds, it's not a conflict
            if (!string.IsNullOrEmpty(currentOwnedHotkey) &&
                hotkey.Equals(currentOwnedHotkey, StringComparison.OrdinalIgnoreCase))
                return true;

            uint mods, vk;
            if (!TryParse(hotkey, out mods, out vk)) return false;

            if (RegisterHotKey(probeHandle, PROBE_HOTKEY_ID, mods, vk))
            {
                UnregisterHotKey(probeHandle, PROBE_HOTKEY_ID);
                return true;
            }
            return false;
        }
    }

    public class HotkeyCaptureBox : TextBox
    {
        public event Action HotkeyChanged;

        public HotkeyCaptureBox()
        {
            ReadOnly = true;
            BackColor = Color.White;
            Cursor = Cursors.Hand;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            return true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            e.SuppressKeyPress = true;
            e.Handled = true;

            Keys key = e.KeyCode;
            if (key == Keys.Escape || key == Keys.Back || key == Keys.Delete)
            {
                Text = "None";
                var ch = HotkeyChanged;
                if (ch != null) ch();
                return;
            }
            if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu ||
                key == Keys.LWin || key == Keys.RWin)
                return;

            // Require either Ctrl/Alt/Shift OR a function key (F1-F24) to avoid hijacking normal typing
            bool isFn = key >= Keys.F1 && key <= Keys.F24;
            if (!e.Control && !e.Alt && !e.Shift && !isFn)
                return;

            Text = HotkeyHelper.Format(e.Control, e.Alt, e.Shift, key);
            var h = HotkeyChanged;
            if (h != null) h();
        }
    }
}
