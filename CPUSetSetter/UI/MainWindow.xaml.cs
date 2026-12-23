using CPUSetSetter.Platforms;
using CPUSetSetter.UI.Tabs.Processes;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;


namespace CPUSetSetter.UI
{
    public partial class MainWindow : Window, IDisposable
    {
        private readonly IGameModeService _gameModeService;
        private bool _isDisposed;

        internal MainWindow(
            IGameModeService gameModeService,
            CancellationToken cancellationToken)
        {
            _gameModeService = gameModeService;

            InitializeComponent();
            ProcessesTabControl.Initialize(gameModeService, cancellationToken);

            PreviewKeyDown += OnPreviewKeyDown;
            PreviewKeyUp += OnPreviewKeyUp;
            Activated += OnActivated;
            Deactivated += OnDeactivated;
            GameModeCheckBox.IsChecked = _gameModeService.IsEnabled;
            GameModeCheckBox.Checked += OnGameModeCheckBoxChanged;
            GameModeCheckBox.Unchecked += OnGameModeCheckBoxChanged;
            _gameModeService.StateChanged += OnGameModeStateChanged;
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_isDisposed)
            {
                e.Cancel = true;
                Hide();
            }
            base.OnClosing(e);
        }

        // Holding Ctrl pauses the process list
        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key is Key.LeftCtrl or Key.RightCtrl)
                SetProcessListPaused(true);
        }

        private void OnPreviewKeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key is Key.LeftCtrl or Key.RightCtrl)
                SetProcessListPaused(IsControlKeyDown());
        }

        private void OnActivated(object? sender, EventArgs e)
        {
            SetProcessListPaused(IsControlKeyDown());
        }

        private void OnDeactivated(object? sender, EventArgs e)
        {
            SetProcessListPaused(false); // The key up event won't be received anymore
        }

        private static bool IsControlKeyDown() => Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl);

        private static void SetProcessListPaused(bool isPaused)
        {
            ProcessesTabViewModel.Instance?.SetListPauseReason(ProcessListPauseReason.UserInput, isPaused);
        }

        private void OnGameModeCheckBoxChanged(object sender, RoutedEventArgs e)
        {
            bool isRequested = GameModeCheckBox.IsChecked == true;
            if (isRequested == _gameModeService.IsEnabled)
                return; // The checkbox was updated to the current state, instead of being clicked by the user

            if (!_gameModeService.TrySetEnabled(isRequested))
                GameModeCheckBox.IsChecked = _gameModeService.IsEnabled;
        }

        private void OnGameModeStateChanged(object? sender, GameModeStateChangedEventArgs e)
        {
            GameModeCheckBox.IsChecked = _gameModeService.IsEnabled;
        }

        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            _gameModeService.StateChanged -= OnGameModeStateChanged;
            ProcessesTabControl.DisposeViewModel();
            GC.SuppressFinalize(this);
        }
    }
}
