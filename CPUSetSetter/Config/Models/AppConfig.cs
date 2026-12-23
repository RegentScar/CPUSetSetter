using CommunityToolkit.Mvvm.ComponentModel;
using CPUSetSetter.Platforms;
using CPUSetSetter.Themes;
using CPUSetSetter.Util;
using System.Collections.ObjectModel;
using System.Windows.Threading;


namespace CPUSetSetter.Config.Models
{
    public partial class AppConfig : ObservableConfigObject
    {
        private static bool _exists = false;
        public static readonly AppConfig Instance = AppConfigFile.Load();
        public static AppConfig Load() => Instance; // Function to more explicitly control when the config gets loaded

        // Delays the saving a little, so that bulk changes don't do 30+ saves in a row
        private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };

        // Masks that can be used by program rules and rule templates
        public ObservableCollection<LogicalProcessorMask> LogicalProcessorMasks { get; }
        // Program rules that define which mask should be used on a specific program
        public ObservableCollection<ProgramRule> ProgramRules { get; }
        // Rules with optional wildcards that can automatically create program rules
        public ObservableCollection<RuleTemplate> RuleTemplates { get; }

        [ObservableProperty]
        private bool _muteHotkeySound;

        [ObservableProperty]
        private bool _startMinimized;

        [ObservableProperty]
        private bool _disableWelcomeMessage;

        [ObservableProperty]
        private bool _showGameModePopup;

        [ObservableProperty]
        private bool _showUpdatePopup;

        [ObservableProperty]
        private bool _clearMasksOnClose;

        [ObservableProperty]
        private bool _keepMasksDuringGameMode;

        [ObservableProperty]
        private Theme _uiTheme;

        public bool IsFirstRun { get; }

        public AppConfig(List<LogicalProcessorMask> logicalProcessorMasks,
            List<ProgramRule> programRules,
            List<RuleTemplate> ruleTemplates,
            bool muteHotkeySound,
            bool startMinimized,
            bool disableWelcomeMessage,
            bool showGameModePopup,
            bool showUpdatePopup,
            bool clearMasksOnClose,
            bool keepMasksDuringGameMode,
            Theme uiTheme,
            bool generateDefaultMasks,
            bool isFirstRun,
            int configVersion,
            bool hasChangesToSave)
        {
            if (_exists)
            {
                throw new InvalidOperationException("Only a single AppConfig can be constructed in the app's lifetime");
            }
            _exists = true;
            _saveTimer.Tick += (_, _) => FlushPendingSave();

            LogicalProcessorMasks = new(logicalProcessorMasks);
            ProgramRules = new(programRules);
            RuleTemplates = new(ruleTemplates);
            _muteHotkeySound = muteHotkeySound;
            _startMinimized = startMinimized;
            _disableWelcomeMessage = disableWelcomeMessage;
            _showGameModePopup = showGameModePopup;
            _showUpdatePopup = showUpdatePopup;
            _clearMasksOnClose = clearMasksOnClose;
            _keepMasksDuringGameMode = keepMasksDuringGameMode;
            _uiTheme = uiTheme;
            IsFirstRun = isFirstRun;

            if (!DisableWelcomeMessage)
            {
                WindowLogger.Write(
                    "Welcome! Here you can apply a Core Mask to a process. Changes are also saved and applied automatically the next time it runs.\n" +
                    "Use the Masks tab to customize your Core Masks and Hotkeys. For the advanced, use the Rules tab to create Templates for entire folders.\n" +
                    "I hope this tool may be of use to you! For questions, issues, feedback or just to say Hi, please comment/open an Issue on GitHub!\n");
            }

            if (CpuInfo.DieDetectionFailed && CpuInfo.Manufacturer == Manufacturer.AMD)
            {
                WindowLogger.Write("INFO: CCD detection does not work on Windows 10. If you have a multi-CCD CPU, you need to create the CCD Core Masks manually.");
            }

            if (generateDefaultMasks)
                AddMissingDefaultMasks("The following default Core Masks have been created");
            else if (configVersion < 2)
                AddMissingDefaultMasks("The following new default Core Masks have been created"); // New default masks were added in config version 2

            if (hasChangesToSave || configVersion < AppConfigFile.ConfigVersion)
                Save();

            SaveOnCollectionChanged(LogicalProcessorMasks);
            SaveOnCollectionChanged(ProgramRules);
            SaveOnCollectionChanged(RuleTemplates);

            AppTheme.ApplyTheme(UiTheme);
        }

        /// <summary>
        /// Initiate a config save
        /// </summary>
        public void Save()
        {
            _saveTimer.Start(); // Does nothing if the timer was already running
        }

        /// <summary>
        /// Save the config now, if there are any changes that haven't been saved yet
        /// </summary>
        public void FlushPendingSave()
        {
            if (!_saveTimer.IsEnabled)
                return;

            _saveTimer.Stop();
            AppConfigFile.Save(this);
        }

        partial void OnUiThemeChanged(Theme value)
        {
            AppTheme.ApplyTheme(value);
        }

        /// <summary>
        /// Create the default masks for this system's CPU that don't exist yet
        /// </summary>
        private void AddMissingDefaultMasks(string logMessage)
        {
            List<string> newNames = [];
            foreach ((string name, List<bool> boolMask) in CpuInfo.DefaultLogicalProcessorMasks)
            {
                if (LogicalProcessorMasks.Any(existing => existing.Name == name))
                    continue;

                newNames.Add(name);
                LogicalProcessorMasks.Add(new(name, MaskApplyType.CPUSet, boolMask, []));
            }

            if (newNames.Count > 0)
                WindowLogger.Write($"{logMessage}: {string.Join(", ", newNames)}");
        }
    }
}
