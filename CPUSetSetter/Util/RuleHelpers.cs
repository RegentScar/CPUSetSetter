using CPUSetSetter.Config.Models;
using CPUSetSetter.UI.Tabs.Processes;


namespace CPUSetSetter.Util
{
    public static class RuleHelpers
    {
        /// <summary>
        /// Clear the mask of any running process, but don't save this to the config.
        /// Used when closing CPU Set Setter
        /// </summary>
        public static void ClearAllProcessMasksNoSave()
        {
            foreach (ProcessListEntryViewModel process in ProcessesTabViewModel.RunningProcesses)
            {
                process.SetMask(LogicalProcessorMask.NoMask, false);
            }
        }

        /// <summary>
        /// Get an already existing Program Rule, otherwise create+add a new Program Rule with the first matching Rule Template.
        /// If no existing Program Rule or matching Rule Template exist, this returns null
        /// </summary>
        public static ProgramRule? GetProgramRuleOrNull(string imagePath)
        {
            // First try to return a matching program rule
            ProgramRule? rule = FindProgramRuleOrNull(imagePath);
            if (rule is not null)
                return rule;

            // Then try to get a RuleTemplate for this process
            RuleTemplate? ruleTemplate = FindRuleTemplateOrNull(imagePath);
            if (ruleTemplate is not null)
            {
                // A RuleTemplate exists. Create a new ProgramRule based on it
                ProgramRule newRule = new(imagePath, ruleTemplate.Mask, false) { MatchingRuleTemplate = ruleTemplate };
                AppConfig.Instance.ProgramRules.Add(newRule);
                return newRule;
            }

            return null; // No program rule exists
        }

        public static bool MaskIsUsedByRules(LogicalProcessorMask mask)
        {
            return AppConfig.Instance.ProgramRules.Any(rule => rule.Mask == mask) ||
                AppConfig.Instance.RuleTemplates.Any(rule => rule.Mask == mask);
        }

        public static ProgramRule? FindProgramRuleOrNull(string imagePath)
        {
            return AppConfig.Instance.ProgramRules.FirstOrDefault(rule => PathsEqual(rule.ProgramPath, imagePath));
        }

        public static RuleTemplate? FindRuleTemplateOrNull(string imagePath)
        {
            return AppConfig.Instance.RuleTemplates.FirstOrDefault(template => template.MatchesPath(imagePath));
        }

        /// <summary>
        /// Compare two paths, ignoring the casing and the type of slashes
        /// </summary>
        public static bool PathsEqual(string path1, string path2)
        {
            if (path1.Length != path2.Length)
                return false;

            return string.Equals(path1, path2, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(NormalizeSlashes(path1), NormalizeSlashes(path2), StringComparison.OrdinalIgnoreCase);
        }

        /// <returns>The same string instance if there was nothing to change</returns>
        public static string NormalizeSlashes(string path)
        {
            return path.Replace('/', '\\');
        }
    }
}
