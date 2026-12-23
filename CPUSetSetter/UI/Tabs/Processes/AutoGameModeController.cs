using CPUSetSetter.Platforms;
using CPUSetSetter.Util;


namespace CPUSetSetter.UI.Tabs.Processes
{
    /// <summary>
    /// Enables Windows Game Mode while at least one running process uses the GameMode mask, and disables it again afterwards.
    /// Game Mode is only disabled if this class enabled it, and the user hasn't toggled it off in the meantime.
    /// Must only be used from the UI thread.
    /// </summary>
    internal sealed class AutoGameModeController : IDisposable
    {
        private readonly IGameModeService _gameModeService;
        private readonly HashSet<ProcessListEntryViewModel> _requesters = [];
        private bool _enabledByController;

        public AutoGameModeController(IGameModeService gameModeService)
        {
            _gameModeService = gameModeService;
            _gameModeService.StateChanged += OnGameModeStateChanged;
        }

        public void Request(ProcessListEntryViewModel process)
        {
            bool isFirst = _requesters.Count == 0;
            // Only the first process enables Game Mode, so that manually disabling it while a game is running is respected
            if (!_requesters.Add(process) || !isFirst || _gameModeService.IsEnabled)
            {
                return;
            }

            if (_gameModeService.TrySetEnabled(true))
            {
                _enabledByController = true;
                WindowLogger.Write($"Enabled Windows Game Mode for '{process.Name}'");
            }
        }

        public void Release(ProcessListEntryViewModel process)
        {
            if (!_requesters.Remove(process) || _requesters.Count > 0 || !_enabledByController)
            {
                return;
            }

            _enabledByController = false;
            if (_gameModeService.IsEnabled && _gameModeService.TrySetEnabled(false))
            {
                WindowLogger.Write($"Disabled Windows Game Mode again, as '{process.Name}' no longer uses it");
            }
        }

        private void OnGameModeStateChanged(object? sender, GameModeStateChangedEventArgs e)
        {
            // Events arrive delayed, so check the current state instead of the one in the event
            if (!_gameModeService.IsEnabled)
            {
                _enabledByController = false;
            }
        }

        public void Dispose()
        {
            _gameModeService.StateChanged -= OnGameModeStateChanged;
        }
    }
}
