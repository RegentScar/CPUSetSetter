using CPUSetSetter.Config.Models;
using CPUSetSetter.Platforms;
using CPUSetSetter.Themes;
using CPUSetSetter.Util;
using System.IO;
using System.Text.Json;


namespace CPUSetSetter.Config
{
    public static class AppConfigFile
    {
        public const int ConfigVersion = 4;

        private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true, RespectNullableAnnotations = true };

        private static readonly string _configPath;
        private static readonly string _saveTempPath;
        private static readonly string _backupNameTemplate;

        static AppConfigFile()
        {
            string portableConfigPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "CPUSetSetter_config.json");

            string configDirectory;
            if (File.Exists(portableConfigPath))
            {
                // If the config file is placed in the same directory as CPUSetSetter.exe, use it as the portable config location
                configDirectory = AppDomain.CurrentDomain.BaseDirectory;
            }
            else
            {
                // Otherwise, place it in AppData
                configDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CPU Set Setter");
                Directory.CreateDirectory(configDirectory);
            }

            _configPath = Path.Combine(configDirectory, "CPUSetSetter_config.json");
            _saveTempPath = Path.Combine(configDirectory, "CPUSetSetter_config_new.json");
            _backupNameTemplate = Path.Combine(configDirectory, "CPUSetSetter_config_backup{0}.json");
        }

        public static void Save(AppConfig config)
        {
            try
            {
                // Save the new config to a temp file before overwriting the config, in case the writing fails halfway
                File.WriteAllBytes(_saveTempPath, JsonSerializer.SerializeToUtf8Bytes(ConfigToJson(config), _jsonOptions));
                File.Move(_saveTempPath, _configPath, true);
            }
            catch (Exception ex)
            {
                WindowLogger.Write($"Failed to write config: {ex}");
            }
        }

        public static AppConfig Load()
        {
            if (!File.Exists(_configPath))
            {
                // The config file does not exist yet, use the defaults
                return JsonToConfig(new(), generateDefaultMasks: true, isFirstRun: true);
            }

            ConfigJson configJson;
            try
            {
                configJson = JsonSerializer.Deserialize<ConfigJson>(File.ReadAllBytes(_configPath), _jsonOptions)
                    ?? throw new JsonException("The config is empty");
            }
            catch (Exception ex)
            {
                // The config file was likely corrupt, use the defaults
                WindowLogger.Write($"Failed to read config: {ex}\n");
                BackupConfig("Your config has been reset.");
                return JsonToConfig(new(), generateDefaultMasks: true, isFirstRun: false);
            }
            return JsonToConfig(configJson, generateDefaultMasks: false, isFirstRun: false);
        }

        private static void BackupConfig(string reason)
        {
            try
            {
                int i = 0;
                string backupName;
                do
                {
                    backupName = string.Format(_backupNameTemplate, i++);
                }
                while (File.Exists(backupName));

                File.Copy(_configPath, backupName, false);
                WindowLogger.Write($"{reason} The old config was backed up to '{backupName}'");
            }
            catch (Exception ex)
            {
                WindowLogger.Write($"{reason} Unable to make a backup of your old config: {ex.Message}");
            }
        }

        /// <summary>
        /// Construct the AppConfig. Any invalid parts of the config are left out, after making a backup
        /// </summary>
        private static AppConfig JsonToConfig(ConfigJson configJson, bool generateDefaultMasks, bool isFirstRun)
        {
            bool hadError = false;
            void LogError(string message)
            {
                WindowLogger.Write($"Config file contained {message}");
                hadError = true;
            }

            List<VKey> ParseHotkeys(List<string> hotkeyNames)
            {
                List<VKey> hotkeys = [];
                foreach (string hotkeyName in hotkeyNames)
                {
                    if (Enum.TryParse(hotkeyName, out VKey hotkey))
                        hotkeys.Add(hotkey);
                    else
                        LogError($"an unknown hotkey '{hotkeyName}'. The hotkey was removed.");
                }
                return hotkeys;
            }

            // Put the built-in Masks at the front of the masks
            List<LogicalProcessorMask> masks =
            [
                LogicalProcessorMask.InitNoMask(ParseHotkeys(configJson.NoMaskHotkeys)),
                LogicalProcessorMask.InitGameMode(ParseHotkeys(configJson.GameModeHotkeys))
            ];
            LogicalProcessorMask? FindMask(string name) => masks.Find(mask => mask.Name == name);

            // Construct the LogicalProcessorMask models from the config
            foreach (LogicalProcessorMaskJson jsonMask in configJson.Masks)
            {
                if (FindMask(jsonMask.Name) is not null)
                {
                    LogError($"multiple masks with the same name '{jsonMask.Name}'. The duplicate was removed.");
                    continue;
                }
                if (jsonMask.BoolMask.Count != CpuInfo.LogicalProcessorCount)
                {
                    LogError($"incorrect mask length in mask '{jsonMask.Name}'. The invalid mask was removed.");
                    continue;
                }
                if (!Enum.TryParse(jsonMask.MaskType, out MaskApplyType maskType) || maskType is not (MaskApplyType.CPUSet or MaskApplyType.Affinity))
                {
                    LogError($"an invalid type in mask '{jsonMask.Name}'. It was changed to a CPU Set.");
                    maskType = MaskApplyType.CPUSet;
                }
                masks.Add(new(jsonMask.Name, maskType, jsonMask.BoolMask, ParseHotkeys(jsonMask.Hotkeys)));
            }

            // Construct the ProgramRule models from the config
            List<ProgramRule> programRules = [];
            foreach (ProgramRuleJson jsonRule in configJson.ProgramRules)
            {
                if (FindMask(jsonRule.LogicalProcessorMaskName) is LogicalProcessorMask mask)
                    programRules.Add(new(jsonRule.ProgramPath, mask, jsonRule.AutoReapply));
                else
                    LogError($"a rule for '{jsonRule.ProgramPath}' with the missing mask '{jsonRule.LogicalProcessorMaskName}'. The rule was removed.");
            }

            // Construct the RuleTemplate models from the config
            List<RuleTemplate> ruleTemplates = [];
            foreach (RuleTemplateJson jsonTemplate in configJson.RuleTemplates)
            {
                if (FindMask(jsonTemplate.LogicalProcessorMaskName) is LogicalProcessorMask mask)
                    ruleTemplates.Add(new(jsonTemplate.RuleGlob, mask));
                else
                    LogError($"a template '{jsonTemplate.RuleGlob}' with the missing mask '{jsonTemplate.LogicalProcessorMaskName}'. The template was removed.");
            }

            if (!Enum.TryParse(configJson.UiTheme, out Theme uiTheme) || !Enum.IsDefined(uiTheme))
            {
                LogError($"an unknown theme '{configJson.UiTheme}'. It was changed to the default.");
                uiTheme = Theme.System;
            }

            if (hadError)
                BackupConfig("Your config contained an error.");

            return new(masks,
                programRules,
                ruleTemplates,
                muteHotkeySound: configJson.MuteHotKeySound,
                startMinimized: configJson.StartMinimized,
                disableWelcomeMessage: configJson.DisableWelcomeMessage,
                showGameModePopup: configJson.ShowGameModePopup,
                showUpdatePopup: configJson.ShowUpdatePopup,
                clearMasksOnClose: configJson.ClearMasksOnClose,
                keepMasksDuringGameMode: configJson.KeepMasksDuringGameMode,
                uiTheme: uiTheme,
                generateDefaultMasks: generateDefaultMasks,
                isFirstRun: isFirstRun,
                configVersion: configJson.ConfigVersion,
                hasChangesToSave: hadError);
        }

        private static ConfigJson ConfigToJson(AppConfig config)
        {
            static List<string> HotkeysToJson(LogicalProcessorMask mask) => mask.Hotkeys.Select(hotkey => hotkey.ToString()).ToList();

            return new()
            {
                NoMaskHotkeys = HotkeysToJson(LogicalProcessorMask.NoMask),
                GameModeHotkeys = HotkeysToJson(LogicalProcessorMask.GameMode),
                Masks = config.LogicalProcessorMasks.Where(mask => !mask.IsBuiltIn).Select(mask => new LogicalProcessorMaskJson
                {
                    Name = mask.Name,
                    BoolMask = mask.BoolMask.ToList(),
                    MaskType = mask.MaskType.ToString(),
                    Hotkeys = HotkeysToJson(mask)
                }).ToList(),
                ProgramRules = config.ProgramRules.Select(rule => new ProgramRuleJson
                {
                    ProgramPath = rule.ProgramPath,
                    LogicalProcessorMaskName = rule.Mask.Name,
                    AutoReapply = rule.AutoReapply
                }).ToList(),
                RuleTemplates = config.RuleTemplates.Select(template => new RuleTemplateJson
                {
                    RuleGlob = template.RuleGlob,
                    LogicalProcessorMaskName = template.Mask.Name
                }).ToList(),
                MuteHotKeySound = config.MuteHotkeySound,
                StartMinimized = config.StartMinimized,
                DisableWelcomeMessage = config.DisableWelcomeMessage,
                ShowGameModePopup = config.ShowGameModePopup,
                ShowUpdatePopup = config.ShowUpdatePopup,
                ClearMasksOnClose = config.ClearMasksOnClose,
                KeepMasksDuringGameMode = config.KeepMasksDuringGameMode,
                UiTheme = config.UiTheme.ToString(),
                ConfigVersion = ConfigVersion
            };
        }

        // The structure of the config file. The initial values are used when a value is missing from the file
        private sealed record ConfigJson
        {
            public List<string> NoMaskHotkeys { get; init; } = [];
            public List<string> GameModeHotkeys { get; init; } = [];
            public List<LogicalProcessorMaskJson> Masks { get; init; } = [];
            public List<ProgramRuleJson> ProgramRules { get; init; } = [];
            public List<RuleTemplateJson> RuleTemplates { get; init; } = [];
            public bool MuteHotKeySound { get; init; }
            public bool StartMinimized { get; init; }
            public bool DisableWelcomeMessage { get; init; }
            public bool ShowGameModePopup { get; init; } = true;
            public bool ShowUpdatePopup { get; init; } = true;
            public bool ClearMasksOnClose { get; init; }
            public bool KeepMasksDuringGameMode { get; init; }
            public string UiTheme { get; init; } = nameof(Theme.System);
            public int ConfigVersion { get; init; } // Used to migrate config files
        }

        private sealed record LogicalProcessorMaskJson
        {
            public string Name { get; init; } = string.Empty;
            public List<bool> BoolMask { get; init; } = [];
            public string MaskType { get; init; } = nameof(MaskApplyType.CPUSet);
            public List<string> Hotkeys { get; init; } = [];
        }

        private sealed record ProgramRuleJson
        {
            public string ProgramPath { get; init; } = string.Empty;
            public string LogicalProcessorMaskName { get; init; } = string.Empty;
            public bool AutoReapply { get; init; }
        }

        private sealed record RuleTemplateJson
        {
            public string RuleGlob { get; init; } = string.Empty;
            public string LogicalProcessorMaskName { get; init; } = string.Empty;
        }
    }
}
