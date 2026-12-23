using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CPUSetSetter.Config.Models;
using CPUSetSetter.Util;
using Microsoft.Win32;


namespace CPUSetSetter.UI.Tabs.Rules
{
    public partial class CreateProgramRuleWindowViewModel : ObservableObject
    {
        private readonly Action _closeWindow;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanCreate))]
        private string _rulePath = string.Empty;

        [ObservableProperty]
        private LogicalProcessorMask _selectedMask = LogicalProcessorMask.NoMask;

        public bool CanCreate => RulePath.Length > 0 && !AppConfig.Instance.ProgramRules.Any(existingRule => RuleHelpers.PathsEqual(existingRule.ProgramPath, RulePath));

        [RelayCommand]
        private void OpenBrowseDialog()
        {
            OpenFileDialog dialog = new() { Filter = "All Files (*.*)|*.*" };
            if (dialog.ShowDialog() == true)
            {
                RulePath = dialog.FileName;
            }
        }

        [RelayCommand]
        private void CreateProgramRule()
        {
            // Create, add and apply the new ProgramRule
            ProgramRule programRule = new(RulePath, SelectedMask, false) { MatchingRuleTemplate = RuleHelpers.FindRuleTemplateOrNull(RulePath) };
            AppConfig.Instance.ProgramRules.Add(programRule);
            programRule.SetMask(SelectedMask, false);
            _closeWindow();
        }

        public CreateProgramRuleWindowViewModel(Action closeWindow)
        {
            _closeWindow = closeWindow;
        }
    }
}
