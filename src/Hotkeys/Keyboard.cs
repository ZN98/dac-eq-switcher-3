using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DacEqSwitcher
{
    /// Keys that work everywhere in Windows.
    interface IKeyboard : IDisposable
    {
        /// Asks for a key. False if Windows or another program has it. repeats: Pressed comes again and again while it is held.
        bool Register(int id, int modifiers, int key, bool repeats);
        void Unregister(int id);
        bool IsDown(int key);
        event Action<int> Pressed;
    }

    /// Windows tells about the keys that were asked for and no others, so nothing is watched and nothing runs until one is pressed.
    sealed class Keyboard : NativeWindow, IKeyboard
    {
        const int HotkeyMessage = 0x0312, NoRepeat = 0x4000;
        static readonly IntPtr messagesOnly = new IntPtr(-3);

        public event Action<int> Pressed;

        public Keyboard() => CreateHandle(new CreateParams { Parent = messagesOnly });

        public bool Register(int id, int modifiers, int key, bool repeats) => RegisterHotKey(Handle, id, modifiers | (repeats ? 0 : NoRepeat), key);
        public void Unregister(int id) => UnregisterHotKey(Handle, id);
        public bool IsDown(int key) => GetAsyncKeyState(key) < 0;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == HotkeyMessage) Pressed?.Invoke(m.WParam.ToInt32());
            base.WndProc(ref m);
        }

        public void Dispose() => DestroyHandle();

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, int modifiers, int key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    }

    /// The names of keys, and which can be a hotkey on their own.
    static class Keys
    {
        public const int Alt = 1, Ctrl = 2, Shift = 4, Win = 8;

        static readonly Dictionary<int, string> names = new Dictionary<int, string>
        {
            { 0x03, "Break" }, { 0x08, "Backspace" }, { 0x09, "Tab" }, { 0x0D, "Enter" }, { 0x13, "Pause" }, { 0x14, "Caps Lock" }, { 0x1B, "Esc" }, { 0x20, "Space" },
            { 0x21, "Page Up" }, { 0x22, "Page Down" }, { 0x23, "End" }, { 0x24, "Home" }, { 0x25, "Left" }, { 0x26, "Up" }, { 0x27, "Right" }, { 0x28, "Down" },
            { 0x2C, "Print Screen" }, { 0x2D, "Insert" }, { 0x2E, "Delete" }, { 0x5D, "Menu" }, { 0x6A, "Num *" }, { 0x6B, "Num +" }, { 0x6D, "Num -" }, { 0x6E, "Num ." }, { 0x6F, "Num /" },
            { 0x90, "Num Lock" }, { 0x91, "Scroll Lock" }, { 0xA6, "Browser Back" }, { 0xA7, "Browser Forward" }, { 0xA8, "Browser Refresh" }, { 0xA9, "Browser Stop" },
            { 0xAA, "Browser Search" }, { 0xAB, "Browser Favourites" }, { 0xAC, "Browser Home" }, { 0xAD, "Volume Mute" }, { 0xAE, "Volume Down" }, { 0xAF, "Volume Up" },
            { 0xB0, "Next Track" }, { 0xB1, "Previous Track" }, { 0xB2, "Stop" }, { 0xB3, "Play/Pause" }, { 0xB4, "Mail" }, { 0xB5, "Media" }, { 0xB6, "App 1" }, { 0xB7, "App 2" },
        };

        /// Each key by itself, as in Ctrl, Alt, M.
        public static List<string> Names(int modifiers, int key)
        {
            var list = new List<string>();
            if ((modifiers & Ctrl) != 0) list.Add("Ctrl");
            if ((modifiers & Alt) != 0) list.Add("Alt");
            if ((modifiers & Shift) != 0) list.Add("Shift");
            if ((modifiers & Win) != 0) list.Add("Win");
            if (key != 0) list.Add(Name(key));
            return list;
        }

        static string Name(int key)
        {
            if (names.TryGetValue(key, out string name)) return name;
            if (key >= '0' && key <= '9' || key >= 'A' && key <= 'Z') return ((char)key).ToString();
            if (key >= 0x60 && key <= 0x69) return "Num " + (key - 0x60);
            if (key >= 0x70 && key <= 0x87) return "F" + (key - 0x6F);
            char sign = Sign(key);   // the rest is different on every keyboard
            return sign > ' ' ? char.ToUpper(sign).ToString() : "Key " + key;
        }

        static char Sign(int key)
        {
            const uint ToCharacter = 2;
            try { return (char)(MapVirtualKey((uint)key, ToCharacter) & 0x7FFF); }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) { return '\0'; }
        }

        /// Without Ctrl, Alt or Win, a key that is used for typing or moving about would be lost to every other program.
        public static bool NeedsModifier(int key, int modifiers)
        {
            if ((modifiers & (Ctrl | Alt | Win)) != 0) return false;
            bool free = key >= 0x60 && key <= 0x87 || key >= 0xA6 && key <= 0xB7 || key == 0x13 || key == 0x2C || key == 0x91;
            return !free;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MapVirtualKeyW")] static extern uint MapVirtualKey(uint key, uint kind);
    }
}
