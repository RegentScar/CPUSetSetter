using CommunityToolkit.Mvvm.ComponentModel;
using CPUSetSetter.Util;
using CPUSetSetter.UI.Tabs.Processes;


namespace CPUSetSetter.Config.Models
{
    /// <summary>
    /// A rule indicating which program paths should be affected by a certain LogicalProcessorMask
    /// </summary>
    public partial class ProgramRule : ObservableConfigObject
    {
        private readonly HashSet<ProcessListEntryViewModel> _runningProcesses = [];
        private bool _isRemoved = false;

        public string ProgramPath { get; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsDeviatingFromRuleTemplate))]
        private LogicalProcessorMask _mask;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsDeviatingFromRuleTemplate))]
        private RuleTemplate? _matchingRuleTemplate;

        [ObservableProperty]
        private bool _autoReapply;

        public bool HasRunningProcesses => _runningProcesses.Count >= 1;
        public bool IsDeviatingFromRuleTemplate => MatchingRuleTemplate is not null && MatchingRuleTemplate.Mask != Mask;

        public ProgramRule(string programPath, LogicalProcessorMask mask, bool autoReapply)
        {
            ProgramPath = programPath;
            _mask = mask;
            _autoReapply = autoReapply;

            // Add the processes that are already running
            foreach (ProcessListEntryViewModel process in ProcessesTabViewModel.RunningProcesses)
            {
                if (RuleHelpers.PathsEqual(ProgramPath, process.ImagePath))
                    AddRunningProcess(process);
            }
        }

        protected override void MarkConfigSaveExcludeProperties(ICollection<string> ignoredProperties)
        {
            base.MarkConfigSaveExcludeProperties(ignoredProperties);
            ignoredProperties.Add(nameof(MatchingRuleTemplate));
            ignoredProperties.Add(nameof(HasRunningProcesses));
            ignoredProperties.Add(nameof(IsDeviatingFromRuleTemplate));
        }

        public void AddRunningProcess(ProcessListEntryViewModel process)
        {
            _runningProcesses.Add(process);
            process.AutoReapply = AutoReapply;
            OnPropertyChanged(nameof(HasRunningProcesses));
        }

        public void RemoveRunningProcess(ProcessListEntryViewModel process)
        {
            _runningProcesses.Remove(process);
            OnPropertyChanged(nameof(HasRunningProcesses));
        }

        /// <summary>
        /// Set the Mask of this Program Rule, and apply it to its running processes
        /// </summary>
        /// <param name="shouldAutoRemove">Remove this Program Rule if the new Mask makes it redundant</param>
        /// <returns>true if the Mask was successfully applied to every process</returns>
        public bool SetMask(LogicalProcessorMask newMask, bool shouldAutoRemove)
        {
            Mask = newMask;
            bool allSuccess = ApplyMaskToRunningProcesses();

            // A NoMask rule is redundant when AutoReapply is off, and there is no matching RuleTemplate that it overrides
            if (shouldAutoRemove && Mask.MaskType == MaskApplyType.NoMask && !AutoReapply && MatchingRuleTemplate is null)
                Remove();

            return allSuccess;
        }

        /// <returns>true if every process has the Mask successfully applied</returns>
        private bool ApplyMaskToRunningProcesses()
        {
            bool allSuccess = true;
            foreach (ProcessListEntryViewModel process in _runningProcesses)
            {
                // This does nothing for processes that already have this Mask
                allSuccess &= process.SetMask(Mask, false);
            }
            return allSuccess;
        }

        /// <summary>
        /// Try to remove itself. Removing is not allowed when there is both a matching RuleTemplate and at least one process of this Rule.
        /// When removing is not allowed, set the Rule processes to the mask of the RuleTemplate.
        /// When removing is allowed, set the Rule processes to NoMask and remove this Rule.
        /// </summary>
        public void TryRemove()
        {
            if (MatchingRuleTemplate is not null && HasRunningProcesses)
            {
                // Removing this ProgramRule is not allowed. Set it to the RuleTemplate's mask instead
                SetMask(MatchingRuleTemplate.Mask, false);
                return;
            }

            foreach (ProcessListEntryViewModel process in _runningProcesses)
            {
                process.SetMask(LogicalProcessorMask.NoMask, false);
            }
            Remove();
        }

        private void Remove()
        {
            _isRemoved = true;
            AppConfig.Instance.ProgramRules.Remove(this); // Remove (and so also Dispose) itself
        }

        partial void OnMaskChanged(LogicalProcessorMask value)
        {
            ApplyMaskToRunningProcesses();
            UpdateDeviationStateToRuleTemplate();
        }

        partial void OnAutoReapplyChanged(bool value)
        {
            // Apply the new AutoReapply state to every process of this Program Rule
            foreach (ProcessListEntryViewModel process in _runningProcesses)
            {
                process.AutoReapply = value;
            }
        }

        partial void OnMatchingRuleTemplateChanged(RuleTemplate? oldValue, RuleTemplate? newValue)
        {
            if (oldValue is not null)
            {
                oldValue.MaskChanged -= OnMatchingRuleTemplateMaskChanged;
                oldValue.MaskReapplied -= OnMatchingRuleTemplateReapplied;
                oldValue.RemoveDeviatingProgramRule(this);
            }

            if (newValue is not null)
            {
                newValue.MaskChanged += OnMatchingRuleTemplateMaskChanged;
                newValue.MaskReapplied += OnMatchingRuleTemplateReapplied;
                UpdateDeviationStateToRuleTemplate();
            }
        }

        private void OnMatchingRuleTemplateMaskChanged(object? sender, EventArgs e)
        {
            OnPropertyChanged(nameof(IsDeviatingFromRuleTemplate));
            UpdateDeviationStateToRuleTemplate();
        }

        /// <summary>
        /// Tell the MatchingRuleTemplate (if present) what the current deviation state is
        /// </summary>
        private void UpdateDeviationStateToRuleTemplate()
        {
            if (MatchingRuleTemplate is null)
                return;

            if (IsDeviatingFromRuleTemplate)
                MatchingRuleTemplate.AddDeviatingProgramRule(this);
            else
                MatchingRuleTemplate.RemoveDeviatingProgramRule(this);
        }

        private void OnMatchingRuleTemplateReapplied(object? sender, EventArgs e)
        {
            if (MatchingRuleTemplate is not null)
                Mask = MatchingRuleTemplate.Mask;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (!_isRemoved)
                    throw new InvalidOperationException("ProgramRule is only allowed to be Disposed by Remove()!");

                foreach (ProcessListEntryViewModel process in _runningProcesses)
                {
                    process.AutoReapply = false;
                }
                _runningProcesses.Clear();
                MatchingRuleTemplate = null; // Unsubscribe from the RuleTemplate, and stop counting as a deviating rule
            }
            base.Dispose(disposing);
        }
    }
}
