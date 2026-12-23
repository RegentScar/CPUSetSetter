using CommunityToolkit.Mvvm.ComponentModel;
using CPUSetSetter.Config.Models;
using CPUSetSetter.Platforms;
using CPUSetSetter.Util;


namespace CPUSetSetter.UI.Tabs.Processes
{
    /// <summary>
    /// Represents a row in the Processes list
    /// </summary>
    public partial class ProcessListEntryViewModel : ObservableObject, IDisposable
    {
        private readonly IProcessHandler _processHandler;
        private readonly IGameModeService _gameModeService;
        private readonly AutoGameModeController _autoGameMode;
        private LogicalProcessorMask _lastAppliedMask = LogicalProcessorMask.NoMask;
        private bool _isDisposed;

        public uint Pid { get; }
        public string Name { get; }
        public string ImagePath { get; }
        public bool AutoReapply { get; set; }

        private bool GameModeForcesNoMask => _gameModeService.IsEnabled && !AppConfig.Instance.KeepMasksDuringGameMode;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CpuPercentageStr))]
        private double _cpuUsage;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DisplayedMask))]
        [NotifyPropertyChangedFor(nameof(IsMaskAllowed))]
        private LogicalProcessorMask _mask = LogicalProcessorMask.NoMask;

        public LogicalProcessorMask DisplayedMask
        {
            get => IsMaskAllowed ? Mask : LogicalProcessorMask.NoMask;
            set
            {
                // An exited process can still be visible while the list is paused.
                // The value is null when the selected mask gets removed from the ComboBox
                if (!_isDisposed && IsMaskAllowed && value is not null)
                {
                    Mask = value;
                }
            }
        }

        // A process using the GameMode mask must stay editable, or it could never be switched back while it keeps Game Mode enabled
        public bool IsMaskAllowed => !GameModeForcesNoMask || Mask.MaskType == MaskApplyType.GameMode;

        [ObservableProperty]
        private bool _previousApplyFailed;

        public string CpuPercentageStr => CpuUsage == -1 ? "" : $"{CpuUsage * 100:F1}%";

        internal ProcessListEntryViewModel(
            ProcessInfo pInfo,
            IGameModeService gameModeService,
            AutoGameModeController autoGameMode)
        {
            Pid = pInfo.PID;
            Name = pInfo.Name;
            ImagePath = pInfo.ImagePath;
            _processHandler = pInfo.ProcessHandler;
            _gameModeService = gameModeService;
            _autoGameMode = autoGameMode;

            ProgramRule? programRule = RuleHelpers.GetProgramRuleOrNull(pInfo.ImagePath);
            programRule?.AddRunningProcess(this);

            SetMask(programRule?.Mask ?? LogicalProcessorMask.NoMask, false);
            UpdateCpuUsage();
        }

        public void UpdateCpuUsage()
        {
            // Round to what is displayed, so the list doesn't have to be updated and sorted for changes that can't be seen
            CpuUsage = Math.Round(_processHandler.GetCpuUsage(), 3);
        }

        public void ReapplyMask()
        {
            if (GameModeForcesNoMask || Mask.IsBuiltIn)
            {
                return;
            }

            PreviousApplyFailed = !_processHandler.ReapplyMask(Mask);
        }

        public bool SetMask(LogicalProcessorMask newMask, bool updateRule)
        {
            if (newMask == _lastAppliedMask)
            {
                return !PreviousApplyFailed;
            }

            _lastAppliedMask = newMask;
            Mask = newMask;

            RefreshAppliedMask();

            bool ruleSuccess = true;
            if (updateRule && ImagePath.Length != 0)
            {
                ProgramRule? programRule = RuleHelpers.GetProgramRuleOrNull(ImagePath);
                if (programRule is null)
                {
                    programRule = new(ImagePath, newMask, false);
                    AppConfig.Instance.ProgramRules.Add(programRule);
                }
                ruleSuccess = programRule.SetMask(newMask, true);
            }

            return !PreviousApplyFailed && ruleSuccess;
        }

        /// <summary>
        /// Apply the current Mask to the process again, after the Mask or Game Mode has changed
        /// </summary>
        public void RefreshAppliedMask()
        {
            LogicalProcessorMask appliedMask = GameModeForcesNoMask || Mask.IsBuiltIn ? LogicalProcessorMask.NoMask : Mask;
            PreviousApplyFailed = !_processHandler.ApplyMask(appliedMask);
        }

        public void UpdateVisualMask()
        {
            OnPropertyChanged(nameof(DisplayedMask));
            OnPropertyChanged(nameof(IsMaskAllowed));
        }

        partial void OnMaskChanged(LogicalProcessorMask? oldValue, LogicalProcessorMask newValue)
        {
            oldValue!.MaskChanged -= OnMaskEdited; // Mask is never null
            newValue.MaskChanged += OnMaskEdited;

            // Update Game Mode before applying the new mask, as it determines if masks are allowed
            if (newValue.MaskType == MaskApplyType.GameMode)
            {
                _autoGameMode.Request(this);
            }
            else
            {
                _autoGameMode.Release(this);
            }

            SetMask(newValue, true);
        }

        private void OnMaskEdited(object? sender, EventArgs e)
        {
            RefreshAppliedMask();
        }

        public void Dispose()
        {
            _isDisposed = true;
            RuleHelpers.FindProgramRuleOrNull(ImagePath)?.RemoveRunningProcess(this);
            Mask.MaskChanged -= OnMaskEdited;
            _autoGameMode.Release(this);
            _processHandler.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
