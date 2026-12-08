using System;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;

namespace WorkDesk
{
    internal sealed class WorkspaceShortcut
    {
        private const int LeftCtrl = 0xA2;
        private const int RightCtrl = 0xA3;
        private const uint TapInterval = 400;
        internal const int CtrlAlt = -1;
        private int shortcut;
        private int pressedKey;
        private uint pressedAt;
        private int firstCtrl;
        private uint firstReleasedAt;
        private CtrlAltPress ctrlAltPress;

        internal static int Chord(int key, ModifierKeys modifiers)
        {
            if (modifiers == ModifierKeys.None ||
                (modifiers & ~(ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift)) != 0)
                return 0;
            if ((key >= 0x30 && key <= 0x39) || (key >= 0x41 && key <= 0x5A) ||
                (key >= 0x70 && key <= 0x7B))
                return ((int)modifiers << 8) | key;
            return 0;
        }

        private static int Normalize(int value)
        {
            return Chord(value & 0xff, (ModifierKeys)(value >> 8));
        }

        internal static string Describe(int value)
        {
            if (value == CtrlAlt) return "左 Ctrl + 左 Alt";
            value = Normalize(value);
            if (value == 0) return "双击 Ctrl";
            var modifiers = (ModifierKeys)(value >> 8);
            int key = value & 0xff;
            return ((modifiers & ModifierKeys.Control) != 0 ? "Ctrl + " : "") +
                ((modifiers & ModifierKeys.Alt) != 0 ? "Alt + " : "") +
                ((modifiers & ModifierKeys.Shift) != 0 ? "Shift + " : "") +
                (key < 0x70 ? ((char)key).ToString() : KeyInterop.KeyFromVirtualKey(key).ToString());
        }

        internal static int MemoBinding(WorkState state)
        {
            int chord = Normalize(state.MemoShortcut.GetValueOrDefault());
            return chord == 0 || chord == state.WorkspaceShortcut ? CtrlAlt : chord;
        }

        internal bool Process(int value, int key, bool released, uint time, ModifierKeys modifiers)
        {
            if (value != CtrlAlt) value = Normalize(value);
            if (value != shortcut)
            {
                shortcut = value;
                pressedKey = firstCtrl = 0;
                ctrlAltPress = value == CtrlAlt ? new CtrlAltPress() : null;
            }
            if (ctrlAltPress != null) return ctrlAltPress.Process(key, released, modifiers);
            if (shortcut != 0)
            {
                if (key != (shortcut & 0xff)) return false;
                bool wasPressed = pressedKey != 0;
                pressedKey = released ? 0 : key;
                return !released && !wasPressed && Chord(key, modifiers) == shortcut;
            }

            if (key != LeftCtrl && key != RightCtrl)
            {
                if (!released) pressedKey = firstCtrl = 0;
                return false;
            }
            if (!released)
            {
                if (pressedKey == key) return false;
                pressedKey = modifiers == ModifierKeys.None ? key : 0;
                if (pressedKey == 0) firstCtrl = 0;
                pressedAt = time;
                return false;
            }
            if (pressedKey != key) return false;
            pressedKey = 0;
            if (unchecked(time - pressedAt) > TapInterval)
            {
                firstCtrl = 0;
                return false;
            }
            if (firstCtrl == key && unchecked(time - firstReleasedAt) <= TapInterval)
            {
                firstCtrl = 0;
                return true;
            }
            firstCtrl = key;
            firstReleasedAt = time;
            return false;
        }

        private sealed class CtrlAltPress
        {
            private const int LeftAlt = 0xA4;
            private int held;
            private bool clean;
            private bool combined;

            internal bool Process(int key, bool released, ModifierKeys modifiers)
            {
                int bit = key == LeftCtrl ? 1 : key == LeftAlt ? 2 : 0;
                if (bit == 0)
                {
                    if (!released) clean = false;
                    return false;
                }
                if (!released)
                {
                    if ((held & bit) != 0) return false;
                    if (held == 0)
                    {
                        clean = modifiers == ModifierKeys.None;
                        combined = false;
                    }
                    else if (combined)
                        clean = false;
                    held |= bit;
                    combined |= held == 3;
                    return false;
                }
                if ((held & bit) == 0) return false;
                held &= ~bit;
                // Wait for release so Ctrl+Alt with a third key can pass through normally.
                return held == 0 && clean && combined;
            }
        }
    }

    internal sealed class WorkspaceShortcutListener : IDisposable
    {
        private const int LowLevelKeyboard = 13;
        private readonly MainWindow window;
        private readonly Action toggle;
        private readonly Action openMemos;
        private readonly WorkspaceShortcut gesture = new WorkspaceShortcut();
        private readonly WorkspaceShortcut memoGesture = new WorkspaceShortcut();
        private readonly KeyboardHook callback;
        private IntPtr hook;

        public WorkspaceShortcutListener(MainWindow window, Action toggle, Action openMemos)
        {
            this.window = window;
            this.toggle = toggle;
            this.openMemos = openMemos;
            callback = OnKey;
        }

        internal bool Start()
        {
            hook = SetWindowsHookEx(LowLevelKeyboard, callback, GetModuleHandle(null), 0);
            return hook != IntPtr.Zero;
        }

        private IntPtr OnKey(int code, IntPtr message, IntPtr data)
        {
            if (code == 0)
            {
                var input = (KeyboardEvent)Marshal.PtrToStructure(data, typeof(KeyboardEvent));
                int shortcut = window.State.WorkspaceShortcut;
                int memo = WorkspaceShortcut.MemoBinding(window.State);
                // The callback runs before Windows updates the current key's async state.
                // The gesture only needs the state of the other keys.
                var modifiers = (IsDown(0x11) ? ModifierKeys.Control : ModifierKeys.None) |
                    (IsDown(0x12) ? ModifierKeys.Alt : ModifierKeys.None) |
                    (IsDown(0x10) ? ModifierKeys.Shift : ModifierKeys.None) |
                    (IsDown(0x5B) || IsDown(0x5C) ? ModifierKeys.Windows : ModifierKeys.None);
                bool released = (input.Flags & 0x80) != 0;
                bool toggleWindow = gesture.Process(shortcut, input.Key, released, input.Time, modifiers);
                bool showMemos = memoGesture.Process(memo, input.Key, released, input.Time, modifiers);
                if (toggleWindow || showMemos)
                    window.Dispatcher.BeginInvoke(new Action(delegate {
                        if (hook == IntPtr.Zero) return;
                        if (showMemos && WorkspaceShortcut.MemoBinding(window.State) == memo) openMemos();
                        else if (toggleWindow && window.State.WorkspaceShortcut == shortcut) toggle();
                    }));
            }
            return CallNextHookEx(hook, code, message, data);
        }

        private static bool IsDown(int key) { return GetAsyncKeyState(key) < 0; }

        public void Dispose()
        {
            if (hook == IntPtr.Zero) return;
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyboardEvent
        {
            public int Key;
            public int ScanCode;
            public int Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }

        private delegate IntPtr KeyboardHook(int code, IntPtr message, IntPtr data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SetWindowsHookEx(int id, KeyboardHook callback, IntPtr module, uint threadId);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

        [DllImport("user32.dll")]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);
    }
}
