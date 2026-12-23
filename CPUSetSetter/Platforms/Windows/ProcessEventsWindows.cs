using CPUSetSetter.Platforms.Windows;
using CPUSetSetter.Util;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;


namespace CPUSetSetter.Platforms
{
    /// <summary>
    /// Finds created and exited processes by periodically comparing the process list of the system.
    /// This takes a fraction of a millisecond per poll, while WMI process events keep the WMI service busy continuously.
    /// </summary>
    public class ProcessEventsWindows : IProcessEvents
    {
        private const int SystemProcessInformation = 5;
        private const int STATUS_INFO_LENGTH_MISMATCH = unchecked((int)0xC0000004);
        private const int MaxPathLength = 32767;
        private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

        // Reused by each poll, to not allocate anything when no processes have changed
        private byte[] _processListBuffer = new byte[512 * 1024];
        private uint[] _previousPids = [];
        private uint[] _currentPids = new uint[1024];
        private int _previousPidCount;
        private Dictionary<uint, long> _previousCreateTimes = [];
        private Dictionary<uint, long> _currentCreateTimes = [];

        public event EventHandler<ProcessesChangedEventArgs>? ProcessesChanged;

        public async Task MonitorAsync(CancellationToken cancellationToken)
        {
            using PeriodicTimer timer = new(PollInterval);
            try
            {
                do
                {
                    try
                    {
                        PollProcesses();
                    }
                    catch (Exception ex)
                    {
                        WindowLogger.Write($"Unable to update the process list: {ex.Message}");
                    }
                }
                while (await timer.WaitForNextTickAsync(cancellationToken));
            }
            catch (OperationCanceledException)
            {
                // Application shutdown is expected.
            }
        }

        private void PollProcesses()
        {
            // Reading the full process list includes every thread on the system, so only do that when it has changed.
            // The PIDs are ordered by creation time, so their order also changes when a PID is reused by a new process
            int pidCount = ReadPids();
            if (_currentPids.AsSpan(0, pidCount).SequenceEqual(_previousPids.AsSpan(0, _previousPidCount)))
                return;

            List<ProcessInfo> createdProcesses = [];
            List<uint> exitedPids = [];

            _currentCreateTimes.Clear();
            ReadProcessList(createdProcesses);

            foreach ((uint pid, long createTime) in _previousCreateTimes)
            {
                // A different creation time means that the PID was reused by a new process
                if (!_currentCreateTimes.TryGetValue(pid, out long currentCreateTime) || currentCreateTime != createTime)
                    exitedPids.Add(pid);
            }

            (_previousCreateTimes, _currentCreateTimes) = (_currentCreateTimes, _previousCreateTimes);
            (_previousPids, _currentPids) = (_currentPids, _previousPids);
            _previousPidCount = pidCount;

            if (createdProcesses.Count > 0 || exitedPids.Count > 0)
                ProcessesChanged?.Invoke(this, new(exitedPids, createdProcesses));
        }

        /// <summary>
        /// Fill _currentPids with the PIDs of all processes
        /// </summary>
        /// <returns>The number of PIDs</returns>
        private int ReadPids()
        {
            while (true)
            {
                uint bufferSize = (uint)_currentPids.Length * sizeof(uint);
                if (!NativeMethods.EnumProcesses(_currentPids, bufferSize, out uint usedSize))
                    throw new Win32Exception();
                if (usedSize < bufferSize)
                    return (int)(usedSize / sizeof(uint));

                // A completely filled buffer means that there may be more
                _currentPids = new uint[_currentPids.Length + 1024];
            }
        }

        /// <summary>
        /// Fill _currentCreateTimes with all processes, and createdProcesses with those that were not in the previous list
        /// </summary>
        private unsafe void ReadProcessList(List<ProcessInfo> createdProcesses)
        {
            while (true)
            {
                // The image names are pointers into the buffer, so it has to stay pinned while reading the entries
                fixed (byte* buffer = _processListBuffer)
                {
                    int status = NativeMethods.NtQuerySystemInformation(SystemProcessInformation, buffer, (uint)_processListBuffer.Length, out uint requiredLength);
                    if (status == 0)
                    {
                        ReadProcessListEntries(buffer, createdProcesses);
                        return;
                    }
                    if (status != STATUS_INFO_LENGTH_MISMATCH)
                        throw new Win32Exception($"NtQuerySystemInformation failed with status 0x{status:X8}");

                    // Leave some room for processes and threads that are created before the next attempt
                    _processListBuffer = new byte[requiredLength + 128 * 1024];
                }
            }
        }

        private unsafe void ReadProcessListEntries(byte* buffer, List<ProcessInfo> createdProcesses)
        {
            SYSTEM_PROCESS_INFORMATION* entry = (SYSTEM_PROCESS_INFORMATION*)buffer;
            while (true)
            {
                uint pid = (uint)entry->UniqueProcessId;
                _currentCreateTimes[pid] = entry->CreateTime;

                if (!_previousCreateTimes.TryGetValue(pid, out long previousCreateTime) || previousCreateTime != entry->CreateTime)
                {
                    string name = entry->ImageName.Length == 0 ?
                        "System Idle Process"
                        : new string((char*)entry->ImageName.Buffer, 0, entry->ImageName.Length / sizeof(char));
                    createdProcesses.Add(OpenProcess(name, pid));
                }

                if (entry->NextEntryOffset == 0)
                    return;
                entry = (SYSTEM_PROCESS_INFORMATION*)((byte*)entry + entry->NextEntryOffset);
            }
        }

        private static ProcessInfo OpenProcess(string name, uint pid)
        {
            SafeProcessHandle hProcess = NativeMethods.OpenProcess(ProcessAccessFlags.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            string imagePath = hProcess.IsInvalid ? string.Empty : GetImagePath(hProcess);
            return new(name, imagePath, pid, new ProcessHandlerWindows(name, pid, hProcess));
        }

        private static string GetImagePath(SafeProcessHandle hProcess)
        {
            // Practically every path fits in the small buffer
            foreach (int bufferLength in (ReadOnlySpan<int>)[512, MaxPathLength])
            {
                char[] buffer = new char[bufferLength];
                uint length = (uint)buffer.Length;
                if (NativeMethods.QueryFullProcessImageNameW(hProcess, 0, buffer, ref length))
                    return new string(buffer, 0, (int)length);
            }
            return string.Empty;
        }
    }
}
