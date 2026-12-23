using System.Collections.Immutable;


namespace CPUSetSetter.Platforms
{
    public static class HotkeyListener
    {
        private static IHotkeyListener? _default;

#if WINDOWS
        public static IHotkeyListener Default => _default ??= new HotkeyListenerWindows();
#endif
    }

    public interface IHotkeyListener
    {
        void AddCallback(HotkeyCallback callback);
        void RemoveCallback(HotkeyCallback callback);

        /// <summary>
        /// Send every pressed key to the handler, instead of invoking the hotkey callbacks
        /// </summary>
        void StartKeyCapture(Action<VKey> handler);

        /// <summary>
        /// Stop sending pressed keys to the handler. Does nothing when a different handler has started capturing since
        /// </summary>
        void StopKeyCapture(Action<VKey> handler);
    }

    /// <summary>
    /// A callback that gets invoked on the UI thread when exactly these keys are pressed
    /// </summary>
    public sealed class HotkeyCallback
    {
        public ImmutableArray<VKey> VKeys { get; }
        public Action Pressed { get; }

        public HotkeyCallback(ImmutableArray<VKey> vKeys, Action pressed)
        {
            VKeys = vKeys;
            Pressed = pressed;
        }
    }
}
