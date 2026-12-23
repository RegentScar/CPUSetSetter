using CommunityToolkit.Mvvm.ComponentModel;
using CPUSetSetter.Platforms;
using CPUSetSetter.UI.Tabs.Processes;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Collections.Specialized;


namespace CPUSetSetter.Config.Models
{
    /// <summary>
    /// Represents a boolean mask of the logical processors, indicating which ones should be enabled, and which ones disabled
    /// </summary>
    public partial class LogicalProcessorMask : ObservableConfigObject
    {
        public static LogicalProcessorMask NoMask { get; private set; } = CreateNoMask([]);

        /// <summary>
        /// Built-in entry that doesn't restrict any cores, but keeps Windows Game Mode enabled while a process is using it
        /// </summary>
        public static LogicalProcessorMask GameMode { get; private set; } = CreateGameMode([]);

        /// <summary>
        /// Built-in masks always exist. They have no editable cores and cannot be removed
        /// </summary>
        public bool IsBuiltIn => MaskType is MaskApplyType.NoMask or MaskApplyType.GameMode;

        private HotkeyCallback? _hotkeyCallback; // null when there are no Hotkeys

        [ObservableProperty]
        private string _name;

        [ObservableProperty]
        private string _displayName;

        [ObservableProperty]
        private MaskApplyType _maskType;

        public ObservableCollection<bool> BoolMask { get; init; }

        public ObservableCollection<VKey> Hotkeys { get; init; }

        public event EventHandler<EventArgs>? MaskChanged;

        private LogicalProcessorMask(string name, string displayName, MaskApplyType maskType, List<bool> mask, List<VKey> hotkeys)
        {
            _name = name;
            _displayName = displayName;
            _maskType = maskType;
            BoolMask = new(mask);
            Hotkeys = new(hotkeys);

            SaveOnCollectionChanged(BoolMask);
            SaveOnCollectionChanged(Hotkeys);

            Hotkeys.CollectionChanged += OnHotkeysCollectionChanged;
            BoolMask.CollectionChanged += OnMaskBitChanged;

            RegisterHotkeyCallback();
        }

        private static LogicalProcessorMask CreateNoMask(List<VKey> hotkeys) =>
            new("<no mask>", string.Empty, MaskApplyType.NoMask, [], hotkeys);

        private static LogicalProcessorMask CreateGameMode(List<VKey> hotkeys) =>
            new("<game mode>", "Game Mode", MaskApplyType.GameMode, [], hotkeys);

        /// <summary>
        /// Constructor for creating a new logical processor mask
        /// </summary>
        public LogicalProcessorMask(string name, MaskApplyType maskType, List<bool> mask, List<VKey> hotkeys) : this(name, name, maskType, mask, hotkeys) { }

        /// <summary>
        /// Create a new NoMask with a given hotkey.
        /// THIS SHOULD ONLY EVER BE CALLED DURING CONFIG LOADING
        /// </summary>
        public static LogicalProcessorMask InitNoMask(List<VKey> hotkeys)
        {
            NoMask.Dispose();
            NoMask = CreateNoMask(hotkeys);
            return NoMask;
        }

        /// <summary>
        /// Create a new GameMode mask with a given hotkey.
        /// THIS SHOULD ONLY EVER BE CALLED DURING CONFIG LOADING
        /// </summary>
        public static LogicalProcessorMask InitGameMode(List<VKey> hotkeys)
        {
            GameMode.Dispose();
            GameMode = CreateGameMode(hotkeys);
            return GameMode;
        }

        public void Remove()
        {
            // Remove all RuleTemplates that are using this Mask
            RuleTemplate.RemoveAllUsingMask(this);

            // Remove any program rules that were using this mask
            for (int i = AppConfig.Instance.ProgramRules.Count - 1; i >= 0; --i)
            {
                if (AppConfig.Instance.ProgramRules[i].Mask == this)
                {
                    AppConfig.Instance.ProgramRules[i].TryRemove();
                }
            }

            // Finally, also remove the mask from any processes where the ImagePath couldn't be read (and so there was no ProgramRule to clear it)
            foreach (ProcessListEntryViewModel process in ProcessesTabViewModel.RunningProcesses)
            {
                if (process.Mask == this)
                    process.SetMask(NoMask, false);
            }

            // Remove self from config, which in turn calls Dispose()
            AppConfig.Instance.LogicalProcessorMasks.Remove(this);
        }

        private void OnHotkeysCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            UnregisterHotkeyCallback();
            RegisterHotkeyCallback();
        }

        private void RegisterHotkeyCallback()
        {
            if (Hotkeys.Count == 0)
                return;

            _hotkeyCallback = new(Hotkeys.ToImmutableArray(), () => ProcessesTabViewModel.Instance?.OnMaskHotkeyPressed(this));
            HotkeyListener.Default.AddCallback(_hotkeyCallback);
        }

        private void UnregisterHotkeyCallback()
        {
            if (_hotkeyCallback is null)
                return;

            HotkeyListener.Default.RemoveCallback(_hotkeyCallback);
            _hotkeyCallback = null;
        }

        private void OnMaskBitChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action != NotifyCollectionChangedAction.Replace)
                throw new ArgumentException("Only Replace actions are allowed for mask bits");

            MaskChanged?.Invoke(this, EventArgs.Empty);
        }

        partial void OnMaskTypeChanged(MaskApplyType value)
        {
            MaskChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Hotkeys.CollectionChanged -= OnHotkeysCollectionChanged;
                BoolMask.CollectionChanged -= OnMaskBitChanged;
                UnregisterHotkeyCallback();
            }
            base.Dispose(disposing);
        }
    }

    public enum MaskApplyType
    {
        NoMask,
        CPUSet,
        Affinity,
        GameMode
    }
}
