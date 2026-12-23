using CommunityToolkit.Mvvm.ComponentModel;
using CPUSetSetter.Config.Models;
using CPUSetSetter.Platforms;
using CPUSetSetter.Util;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Threading;


namespace CPUSetSetter.UI.Tabs.Processes
{
    [Flags]
    internal enum ProcessListPauseReason
    {
        None = 0,
        UserInput = 1,
        NotVisible = 2,
        BulkUpdate = 4
    }

    public partial class ProcessesTabViewModel : ObservableObject, IDisposable
    {
        // Adding many processes at once is done with a single refresh of the list
        private const int BulkUpdateThreshold = 20;
        private static readonly TimeSpan ReapplyInterval = TimeSpan.FromSeconds(15);

        public static ProcessesTabViewModel? Instance { get; private set; }

        private readonly Dispatcher _dispatcher;
        private readonly IGameModeService _gameModeService;
        private readonly AutoGameModeController _autoGameMode;
        private readonly ListCollectionView _runningProcessesView;
        private readonly DispatcherTimer _reapplyTimer;
        private ProcessListPauseReason _pauseReasons;
        private bool _isDisposed;

        public static PausableObservableCollection<ProcessListEntryViewModel> RunningProcesses { get; } = [];

        [ObservableProperty]
        private string _processNameFilter = string.Empty;

        internal ProcessesTabViewModel(
            Dispatcher dispatcher,
            IGameModeService gameModeService,
            CancellationToken cancellationToken)
        {
            _dispatcher = dispatcher;
            _gameModeService = gameModeService;
            _autoGameMode = new(gameModeService);
            Instance = this;

            _runningProcessesView = (ListCollectionView)CollectionViewSource.GetDefaultView(RunningProcesses);
            _runningProcessesView.SortDescriptions.Add(new(nameof(ProcessListEntryViewModel.CpuUsage), ListSortDirection.Descending));
            _runningProcessesView.IsLiveSorting = true;
            _runningProcessesView.LiveSortingProperties.Add(nameof(ProcessListEntryViewModel.CpuUsage));
            _runningProcessesView.Filter = item =>
                ((ProcessListEntryViewModel)item).Name.Contains(ProcessNameFilter, StringComparison.OrdinalIgnoreCase);
            SetListPauseReason(ProcessListPauseReason.NotVisible, true); // Until the tab is shown

            AppConfig.Instance.PropertyChanged += OnConfigChanged;
            _gameModeService.StateChanged += OnGameModeStateChanged;
            ProcessEvents.Default.ProcessesChanged += OnProcessesChanged;
            _ = Task.Run(() => ProcessEvents.Default.MonitorAsync(cancellationToken), cancellationToken);

            _reapplyTimer = new(ReapplyInterval, DispatcherPriority.Background, (_, _) => ReapplyMasks(), dispatcher);
        }

        public void OnMaskHotkeyPressed(LogicalProcessorMask mask)
        {
            ProcessListEntryViewModel? foregroundProcess = GetCurrentForegroundProcess();
            if (foregroundProcess is null)
                return;

            // While Game Mode blocks masks, only allow switching a process to or from the GameMode mask
            if (!foregroundProcess.IsMaskAllowed && mask.MaskType != MaskApplyType.GameMode)
                return;

            bool success = foregroundProcess.SetMask(mask, true);
            if (!success)
                HotkeySoundPlayer.PlayError();
            else if (mask.MaskType == MaskApplyType.NoMask)
                HotkeySoundPlayer.Default.PlayCleared();
            else
                HotkeySoundPlayer.Default.PlayApplied();
        }

        internal void UpdateCpuUsages()
        {
            foreach (ProcessListEntryViewModel process in RunningProcesses)
            {
                process.UpdateCpuUsage();
            }
        }

        internal void SetListPauseReason(ProcessListPauseReason reason, bool enabled)
        {
            _dispatcher.VerifyAccess();

            bool wasPaused = _pauseReasons != ProcessListPauseReason.None;
            if (enabled)
                _pauseReasons |= reason;
            else
                _pauseReasons &= ~reason;

            bool isPaused = _pauseReasons != ProcessListPauseReason.None;
            if (isPaused == wasPaused)
                return;

            if (isPaused)
            {
                _runningProcessesView.IsLiveSorting = false;
                RunningProcesses.SuppressNotifications(true);
            }
            else
            {
                RunningProcesses.SuppressNotifications(false);
                _runningProcessesView.IsLiveSorting = true;
            }
        }

        partial void OnProcessNameFilterChanged(string value)
        {
            _runningProcessesView.Refresh();
        }

        private void OnConfigChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(AppConfig.KeepMasksDuringGameMode) && _gameModeService.IsEnabled)
                RefreshGameMode(applyMasks: true);
        }

        private void OnGameModeStateChanged(object? sender, GameModeStateChangedEventArgs e)
        {
            RefreshGameMode(applyMasks: !AppConfig.Instance.KeepMasksDuringGameMode);
        }

        private static void RefreshGameMode(bool applyMasks)
        {
            foreach (ProcessListEntryViewModel process in RunningProcesses)
            {
                if (applyMasks)
                    process.RefreshAppliedMask();
                process.UpdateVisualMask();
            }
        }

        private void OnProcessesChanged(object? sender, ProcessesChangedEventArgs e)
        {
            _dispatcher.InvokeAsync(() =>
            {
                bool isBulkUpdate = e.ExitedPids.Count + e.CreatedProcesses.Count > BulkUpdateThreshold;
                if (isBulkUpdate)
                    SetListPauseReason(ProcessListPauseReason.BulkUpdate, true);

                foreach (uint exitedPid in e.ExitedPids)
                {
                    RemoveProcess(exitedPid);
                }
                foreach (ProcessInfo process in e.CreatedProcesses)
                {
                    AddProcess(process);
                }

                if (isBulkUpdate)
                    SetListPauseReason(ProcessListPauseReason.BulkUpdate, false);
            });
        }

        private void AddProcess(ProcessInfo process)
        {
            if (_isDisposed)
            {
                process.ProcessHandler.Dispose();
                return;
            }

            try
            {
                RunningProcesses.Add(new(process, _gameModeService, _autoGameMode));
            }
            catch (Exception ex)
            {
                WindowLogger.Write($"Unable to add process '{process.Name}': {ex}");
            }
        }

        private static void RemoveProcess(uint pid)
        {
            if (FindProcess(pid) is ProcessListEntryViewModel process)
            {
                process.Dispose();
                RunningProcesses.Remove(process);
            }
        }

        private static ProcessListEntryViewModel? FindProcess(uint pid)
        {
            return RunningProcesses.FirstOrDefault(process => process.Pid == pid);
        }

        private static ProcessListEntryViewModel? GetCurrentForegroundProcess()
        {
            IntPtr hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == 0)
                return null;

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            return FindProcess(pid);
        }

        private static void ReapplyMasks()
        {
            foreach (ProcessListEntryViewModel process in RunningProcesses)
            {
                if (process.AutoReapply)
                    process.ReapplyMask();
            }
        }

        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            _reapplyTimer.Stop();
            ProcessEvents.Default.ProcessesChanged -= OnProcessesChanged;
            AppConfig.Instance.PropertyChanged -= OnConfigChanged;
            _gameModeService.StateChanged -= OnGameModeStateChanged;

            foreach (ProcessListEntryViewModel process in RunningProcesses)
            {
                process.Dispose();
            }
            RunningProcesses.Clear();
            _autoGameMode.Dispose();
            Instance = null;
            GC.SuppressFinalize(this);
        }
    }
}
