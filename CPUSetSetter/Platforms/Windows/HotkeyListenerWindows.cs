using CPUSetSetter.Util;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;


namespace CPUSetSetter.Platforms
{
    /// <summary>
    /// Listens for hotkeys using a low level keyboard hook.
    /// Every key press on the system waits for this hook, so it runs on its own thread where it can't be held up by the UI,
    /// and it is only installed once there is a hotkey to listen for.
    /// </summary>
    public class HotkeyListenerWindows : IHotkeyListener
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;

        private readonly LowLevelKeyboardProc _hookCallback; // Stored to keep the delegate alive while it is used by the hook
        private readonly HashSet<VKey> _pressedKeys = []; // Only used by the hook thread
        private readonly Lock _lock = new();
        private volatile Action<VKey>? _keyCaptureHandler;
        private ImmutableArray<HotkeyCallback> _callbacks = [];
        private bool _isHookStarted;

        public HotkeyListenerWindows()
        {
            _hookCallback = HookCallback;
        }

        public void AddCallback(HotkeyCallback callback)
        {
            using (_lock.EnterScope())
            {
                _callbacks = _callbacks.Add(callback);
                EnsureHookIsStarted();
            }
        }

        public void RemoveCallback(HotkeyCallback callback)
        {
            using (_lock.EnterScope())
            {
                _callbacks = _callbacks.Remove(callback);
            }
        }

        public void StartKeyCapture(Action<VKey> handler)
        {
            using (_lock.EnterScope())
            {
                _keyCaptureHandler = handler;
                EnsureHookIsStarted();
            }
        }

        public void StopKeyCapture(Action<VKey> handler)
        {
            using (_lock.EnterScope())
            {
                if (_keyCaptureHandler == handler)
                    _keyCaptureHandler = null;
            }
        }

        private void EnsureHookIsStarted()
        {
            if (_isHookStarted)
                return;

            _isHookStarted = true;
            Thread hookThread = new(RunHook)
            {
                Name = "Keyboard hook",
                IsBackground = true, // Windows removes the hook when the app exits
                Priority = ThreadPriority.AboveNormal
            };
            hookThread.Start();
        }

        private void RunHook()
        {
            if (NativeMethods.SetWindowsHookExW(WH_KEYBOARD_LL, _hookCallback, 0, 0) == 0)
            {
                WindowLogger.Write($"ERROR: Hotkeys are unavailable: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
                return;
            }
            Dispatcher.Run(); // The hook is invoked by the message loop of the thread that installed it
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                VKey key = (VKey)Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam).vkCode;
                if (wParam is WM_KEYDOWN or WM_SYSKEYDOWN)
                    OnKeyDown(key);
                else
                    _pressedKeys.Remove(key);
            }

            return NativeMethods.CallNextHookEx(0, nCode, wParam, lParam);
        }

        private void OnKeyDown(VKey key)
        {
            // The new state of the key isn't known to IsKeyDown yet, so it is only down when this is a repeat
            bool isRepeat = !_pressedKeys.Add(key) && IsKeyDown(key);
            if (isRepeat)
                return;

            if (_keyCaptureHandler is Action<VKey> captureHandler)
            {
                InvokeOnUIThread(() => captureHandler(key));
                return;
            }

            foreach (HotkeyCallback callback in _callbacks)
            {
                if (!_pressedKeys.IsSupersetOf(callback.VKeys))
                    continue;

                // Sometimes a keyUp event is not sent to the keyboard hook callback
                // Remove any 'pressed' keys that aren't actually pressed anymore
                _pressedKeys.RemoveWhere(pressedKey => pressedKey != key && !IsKeyDown(pressedKey));

                if (_pressedKeys.SetEquals(callback.VKeys))
                    InvokeOnUIThread(callback.Pressed);
            }
        }

        private static bool IsKeyDown(VKey key)
        {
            // Only the most significant bit (the sign) tells if the key is down
            return NativeMethods.GetAsyncKeyState((int)key) < 0;
        }

        private static void InvokeOnUIThread(Action action)
        {
            App.Current?.Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    WindowLogger.Write($"Uncaught exception when handling a hotkey: {ex}");
                }
            });
        }
    }
}
