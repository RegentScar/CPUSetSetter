namespace CPUSetSetter.Platforms
{
    internal interface IGameModeService
    {
        bool IsEnabled { get; }

        /// <summary>
        /// Raised on the UI thread
        /// </summary>
        event EventHandler<GameModeStateChangedEventArgs>? StateChanged;

        bool TrySetEnabled(bool isEnabled);

        /// <summary>
        /// Watch for changes made outside of this app, until cancelled
        /// </summary>
        Task MonitorAsync(CancellationToken cancellationToken);
    }

    internal sealed class GameModeStateChangedEventArgs : EventArgs
    {
        public bool IsEnabled { get; }

        public GameModeStateChangedEventArgs(bool isEnabled)
        {
            IsEnabled = isEnabled;
        }
    }
}
