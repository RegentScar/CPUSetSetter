namespace CPUSetSetter.Platforms
{
    /// <summary>
    /// Provides a listener for newly created and exited processes
    /// </summary>
    public static class ProcessEvents
    {
        private static IProcessEvents? _default;

#if WINDOWS
        public static IProcessEvents Default => _default ??= new ProcessEventsWindows();
#endif
    }

    public interface IProcessEvents
    {
        /// <summary>
        /// Raised on a background thread. The first event contains every process that was already running
        /// </summary>
        event EventHandler<ProcessesChangedEventArgs>? ProcessesChanged;

        /// <summary>
        /// Watch for created and exited processes, until cancelled
        /// </summary>
        Task MonitorAsync(CancellationToken cancellationToken);
    }

    public class ProcessInfo
    {
        public string Name { get; }
        public string ImagePath { get; }
        public uint PID { get; }
        public IProcessHandler ProcessHandler { get; }

        public ProcessInfo(string name, string imagePath, uint pid, IProcessHandler processHandler)
        {
            Name = name;
            ImagePath = imagePath;
            PID = pid;
            ProcessHandler = processHandler;
        }
    }

    public class ProcessesChangedEventArgs : EventArgs
    {
        /// <summary>
        /// Handle these before the created processes, as a PID may have been reused
        /// </summary>
        public IReadOnlyList<uint> ExitedPids { get; }
        public IReadOnlyList<ProcessInfo> CreatedProcesses { get; }

        public ProcessesChangedEventArgs(IReadOnlyList<uint> exitedPids, IReadOnlyList<ProcessInfo> createdProcesses)
        {
            ExitedPids = exitedPids;
            CreatedProcesses = createdProcesses;
        }
    }
}
