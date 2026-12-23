using CPUSetSetter.Util;
using Microsoft.Win32.TaskScheduler;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using Task = Microsoft.Win32.TaskScheduler.Task;


namespace CPUSetSetter.Platforms
{
    public class AutoStarterWindows : IAutoStarter
    {
        private const string AppName = "CPUSetSetter";
        private static readonly string? AppExePath = Environment.ProcessPath;

        public bool IsEnabled
        {
            get
            {
                try
                {
                    using TaskService taskService = new();
                    using Task? task = taskService.GetTask(AppName);
                    return task is not null && task.Definition.Actions.OfType<ExecAction>().Any(ExecutesThisApp);
                }
                catch (Exception ex)
                {
                    WindowLogger.Write($"Failed to read AutoStart Task: {ex.Message}");
                    return false;
                }
            }
        }

        public bool Enable()
        {
            if (AppExePath is null)
                return false;

            if (!Environment.IsPrivilegedProcess)
                return RunElevated(AppExePath, AutoStarter.LaunchArgumentEnable);

            try
            {
                using TaskService taskService = new();
                using TaskDefinition taskDefinition = taskService.NewTask();
                string currentUser = WindowsIdentity.GetCurrent().Name;
                taskDefinition.RegistrationInfo.Description = "Start CPU Set Setter at startup";
                taskDefinition.Principal.UserId = currentUser;
                taskDefinition.Principal.RunLevel = TaskRunLevel.Highest;
                taskDefinition.Principal.LogonType = TaskLogonType.InteractiveToken;

                taskDefinition.Triggers.Add(new LogonTrigger { UserId = null, Enabled = true });

                taskDefinition.Actions.Add(new ExecAction(AppExePath, null, Path.GetDirectoryName(AppExePath)));

                // By default, tasks are stopped after 3 days, only run on AC power and have a below normal priority
                taskDefinition.Settings.ExecutionTimeLimit = TimeSpan.Zero;
                taskDefinition.Settings.DisallowStartIfOnBatteries = false;
                taskDefinition.Settings.StopIfGoingOnBatteries = false;
                taskDefinition.Settings.Priority = ProcessPriorityClass.Normal;

                // This overwrites the task if it already exists
                taskService.RootFolder.RegisterTaskDefinition(AppName, taskDefinition);
                return true;
            }
            catch (Exception ex)
            {
                WindowLogger.Write($"Failed to create AutoStart Task: {ex}");
                return false;
            }
        }

        public bool Disable()
        {
            if (AppExePath is null)
                return false;

            if (!Environment.IsPrivilegedProcess)
                return RunElevated(AppExePath, AutoStarter.LaunchArgumentDisable);

            try
            {
                using TaskService taskService = new();
                taskService.RootFolder.DeleteTask(AppName, false);
                return true;
            }
            catch (Exception ex)
            {
                WindowLogger.Write($"Failed to remove AutoStart Task: {ex}");
                return false;
            }
        }

        private static bool ExecutesThisApp(ExecAction action)
        {
            return string.Equals(action.Path?.Trim('"'), AppExePath, StringComparison.OrdinalIgnoreCase);
        }

        private static bool RunElevated(string exePath, string argument)
        {
            ProcessStartInfo processStartInfo = new()
            {
                FileName = exePath,
                Arguments = argument,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            try
            {
                using Process? process = Process.Start(processStartInfo);
                process?.WaitForExit();
                return process?.ExitCode == 0;
            }
            catch (Win32Exception ex)
            {
                WindowLogger.Write($"Failed to change AutoStart Task: {ex.Message}");
                return false;
            }
        }
    }
}
