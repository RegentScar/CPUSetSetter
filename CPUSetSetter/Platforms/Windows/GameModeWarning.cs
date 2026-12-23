using CPUSetSetter.Config.Models;
using CPUSetSetter.Util;
using System.Windows;


namespace CPUSetSetter.Platforms.Windows
{
    /// <summary>
    /// Warns when Windows Game Mode can conflict with CPU Set Setter masks.
    /// </summary>
    internal sealed class GameModeWarning : IDisposable
    {
        private readonly IGameModeService _gameModeService;

        public GameModeWarning(IGameModeService gameModeService)
        {
            _gameModeService = gameModeService;
            _gameModeService.StateChanged += OnGameModeStateChanged;
        }

        public void ShowIfEnabled()
        {
            if (!_gameModeService.IsEnabled)
                return;

            if (AppConfig.Instance.ShowGameModePopup)
                Application.Current.Dispatcher.InvokeAsync(ShowPopup);
            else
                LogWarning();
        }

        private void ShowPopup()
        {
            MessageBoxResult result = MessageBox.Show(
                "Windows Game Mode is currently enabled.\n" +
                "On AMD CPUs, Game Mode is known to conflict with CPU Set Setter, leading to lower FPS and game crashes.\n" +
                "I am not sure if Intel CPUs are affected too. So if you have one, please share your findings with me on GitHub!\n\n" +
                "Would you like CPU Set Setter to disable Game Mode for you?\n\n" +
                "(This popup can be disabled in the Settings tab)",
                "CPU Set Setter: Windows Game Mode warning",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result == MessageBoxResult.Yes)
                _gameModeService.TrySetEnabled(false);
            else
                LogWarning();
        }

        private static void OnGameModeStateChanged(object? sender, GameModeStateChangedEventArgs e)
        {
            if (e.IsEnabled)
                LogWarning();
        }

        private static void LogWarning()
        {
            if (!AppConfig.Instance.KeepMasksDuringGameMode)
                WindowLogger.Write("WARNING: While Windows Game Mode is enabled, no masks are applied. (This behavior can be disabled in the Settings tab)");
        }

        public void Dispose()
        {
            _gameModeService.StateChanged -= OnGameModeStateChanged;
        }
    }
}
