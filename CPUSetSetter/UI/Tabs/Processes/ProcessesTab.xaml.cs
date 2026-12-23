using CPUSetSetter.Platforms;
using System.Windows.Controls;


namespace CPUSetSetter.UI.Tabs.Processes
{
    public partial class ProcessesTab : Grid
    {
        private static readonly TimeSpan CpuUsageUpdateInterval = TimeSpan.FromSeconds(1);

        private ProcessesTabViewModel? _viewModel;

        public ProcessesTab()
        {
            InitializeComponent();

            Loaded += (_, _) => logBox.ScrollToEnd();
        }

        internal void Initialize(
            IGameModeService gameModeService,
            CancellationToken cancellationToken)
        {
            if (_viewModel is not null)
            {
                throw new InvalidOperationException("ProcessesTab is already initialized");
            }

            _viewModel = new(Dispatcher, gameModeService, cancellationToken);
            DataContext = _viewModel;

            VisibleTimer cpuUsageTimer = new(this, CpuUsageUpdateInterval);
            cpuUsageTimer.IsActiveChanged += (_, _) => _viewModel?.SetListPauseReason(ProcessListPauseReason.NotVisible, !cpuUsageTimer.IsActive);
            cpuUsageTimer.Tick += (_, _) => _viewModel?.UpdateCpuUsages();
        }

        internal void DisposeViewModel()
        {
            _viewModel?.Dispose();
            _viewModel = null;
        }

        private void Log_TextChanged(object sender, TextChangedEventArgs e)
        {
            logBox.ScrollToEnd();
        }
    }
}
