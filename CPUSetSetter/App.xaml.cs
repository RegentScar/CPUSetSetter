using CPUSetSetter.Config.Models;
using CPUSetSetter.Platforms;
using CPUSetSetter.Platforms.Windows;
using CPUSetSetter.TrayIcon;
using CPUSetSetter.UI;
using CPUSetSetter.Util;
using Microsoft.Win32;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Markup;


namespace CPUSetSetter
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private const string MutexName = "CPUSetSetterLock";

        private readonly CancellationTokenSource _applicationLifetimeCancellation = new();
        private AppTrayIcon? _trayIcon;
        private MainWindow? _mainWindow; // Application.MainWindow is already null in OnExit, as WPF closes all windows first
        private Mutex? _singleInstanceMutex;
        private IGameModeService? _gameModeService;
        private GameModeWarning? _gameModeWarning;
        private bool _isShowingException;

        protected override void OnStartup(StartupEventArgs e)
        {
            AddDialogExceptionHandler();

            if (e.Args.Contains(AutoStarter.LaunchArgumentEnable))
            {
                bool success = AutoStarter.Enable();
                Environment.Exit(success ? 0 : 1);
            }
            if (e.Args.Contains(AutoStarter.LaunchArgumentDisable))
            {
                bool success = AutoStarter.Disable();
                Environment.Exit(success ? 0 : 1);
            }

            base.OnStartup(e);

            if (!TryBecomeSingleInstance())
            {
                ShowStartupError("Failed to open: App is already running");
                return;
            }

            try
            {
                _ = CpuInfo.Default; // Analyzes the CPU
            }
            catch (UnsupportedCpu ex)
            {
                ShowStartupError($"This system's CPU is unfortunately not supported: {ex.Message}");
                return;
            }

            AppConfig.Load();
            RuleTemplate.OnConfigLoaded();
            SetAppCulture();

            CancellationToken lifetimeToken = _applicationLifetimeCancellation.Token;
            _gameModeService = new WindowsGameModeService(Dispatcher);
            _gameModeService.StateChanged += OnGameModeStateChanged;
            _ = Task.Run(() => _gameModeService.MonitorAsync(lifetimeToken), lifetimeToken);

            using Stream iconStream = GetResourceStream(new Uri("pack://application:,,,/CPUSetSetter;component/tray.ico")).Stream;
            _trayIcon = new(iconStream);
            _trayIcon.OpenClicked += (_, _) => ShowMainWindow();
            _trayIcon.CloseClicked += (_, _) => ExitAppGracefully();
            _trayIcon.GameModeToggleRequested += (_, isEnabled) => _gameModeService.TrySetEnabled(isEnabled);
            _trayIcon.IsGameModeEnabled = _gameModeService.IsEnabled;

            if (AppConfig.Instance.IsFirstRun)
            {
                PromoteTrayIcon();
            }

            VersionChecker.Instance.RunVersionChecker(lifetimeToken);

            _gameModeWarning = new(_gameModeService);
            _gameModeWarning.ShowIfEnabled();

            _mainWindow = new MainWindow(_gameModeService, lifetimeToken);
            MainWindow = _mainWindow;
            if (!AppConfig.Instance.StartMinimized)
            {
                ShowMainWindow();
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _applicationLifetimeCancellation.Cancel();

            if (_mainWindow is not null) // Otherwise the app closed before it was fully started
            {
                AppConfig.Instance.FlushPendingSave();
                _mainWindow.Dispose();
            }

            _gameModeWarning?.Dispose();
            _trayIcon?.Dispose();
            _singleInstanceMutex?.Dispose();
            _applicationLifetimeCancellation.Dispose();
            base.OnExit(e);
        }

        private void AddDialogExceptionHandler()
        {
            DispatcherUnhandledException += (_, e) =>
            {
                // The UI keeps running while the dialog is open. Don't stack up dialogs if that results in more exceptions
                if (_isShowingException)
                {
                    e.Handled = true;
                    return;
                }

                _isShowingException = true;
                MessageBox.Show($"An error occurred: {e.Exception}", "Unhandled error", MessageBoxButton.OK, MessageBoxImage.Error);
            };
        }

        /// <returns>false if another instance of the app is already running</returns>
        private bool TryBecomeSingleInstance()
        {
            try
            {
                _singleInstanceMutex = new(true, MutexName, out bool isOwned);
                return isOwned;
            }
            catch (UnauthorizedAccessException)
            {
                // The mutex was created by an instance that is running as Admin, while this one is not
                return false;
            }
        }

        private void ShowStartupError(string message)
        {
            MessageBox.Show(message, "CPU Set Setter", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }

        private static void SetAppCulture()
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            Thread.CurrentThread.CurrentUICulture = CultureInfo.CurrentCulture;

            FrameworkElement.LanguageProperty.OverrideMetadata(
                typeof(FrameworkElement),
                new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag))
            );
        }

        /// <summary>
        /// 'Promote' the app's tray icon, meaning it is unhidden from the 'up-arrow' menu
        /// </summary>
        private static void PromoteTrayIcon()
        {
            string? appExePath = Environment.ProcessPath;
            if (appExePath is null)
            {
                return;
            }

            using RegistryKey? notifyKey = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
            if (notifyKey is null)
            {
                return;
            }

            foreach (string subkeyName in notifyKey.GetSubKeyNames())
            {
                using RegistryKey? appKey = notifyKey.OpenSubKey(subkeyName, true);
                if (appKey is null)
                {
                    continue;
                }

                object? exePathValue = appKey.GetValue("ExecutablePath");
                if (exePathValue is null || !string.Equals(exePathValue.ToString(), appExePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                object? isPromoted = appKey.GetValue("IsPromoted");
                if (isPromoted is null)
                {
                    appKey.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                }
            }
        }

        private void OnGameModeStateChanged(object? sender, GameModeStateChangedEventArgs e)
        {
            if (_trayIcon is not null)
                _trayIcon.IsGameModeEnabled = e.IsEnabled;
        }

        private void ShowMainWindow()
        {
            if (_mainWindow is null)
                return;

            _mainWindow.Show();
            _mainWindow.WindowState = WindowState.Normal;
            _mainWindow.Activate();
        }

        private void ExitAppGracefully()
        {
            if (AppConfig.Instance.ClearMasksOnClose)
                RuleHelpers.ClearAllProcessMasksNoSave();

            Shutdown();
        }
    }
}
