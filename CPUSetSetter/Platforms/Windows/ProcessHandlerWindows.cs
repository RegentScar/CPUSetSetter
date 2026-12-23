using CPUSetSetter.Config.Models;
using CPUSetSetter.Util;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;


namespace CPUSetSetter.Platforms.Windows
{
    public class ProcessHandlerWindows : IProcessHandler
    {
        private const int ERROR_ACCESS_DENIED = 5;
        private const int ERROR_INSUFFICIENT_BUFFER = 122;

        private static readonly Dictionary<int, uint> _logicalProcessorToSetId;
        private static readonly Dictionary<uint, int> _setIdToLogicalProcessor;

        private readonly string _executableName;
        private readonly uint _pid;
        private readonly SafeProcessHandle _queryLimitedInfoHandle;
        private SafeProcessHandle? _setLimitedInfoHandle;
        private SafeProcessHandle? _setInfoHandle;
        private MaskApplyType _previousMaskType = MaskApplyType.NoMask;

        private bool _isFirstCpuUsageSample = true;
        private long _lastTimeStamp = 0;
        private TimeSpan _lastTotalCpuTime = TimeSpan.Zero;

        static ProcessHandlerWindows()
        {
            _logicalProcessorToSetId = GetCpuSetIdPerLogicalProcessor();
            _setIdToLogicalProcessor = _logicalProcessorToSetId.ToDictionary(x => x.Value, x => x.Key);
        }

        public ProcessHandlerWindows(string executableName, uint pid, SafeProcessHandle queryHandle)
        {
            _executableName = executableName;
            _pid = pid;
            _queryLimitedInfoHandle = queryHandle;
        }

        public double GetCpuUsage()
        {
            if (_queryLimitedInfoHandle.IsInvalid)
            {
                return -1;
            }

            // Get the current CPU time using GetProcessTimes
            bool success = NativeMethods.GetProcessTimes(_queryLimitedInfoHandle, out FILETIME _, out FILETIME _, out FILETIME kernelTime, out FILETIME userTime);
            if (!success)
            {
                return -1;
            }

            long now = Stopwatch.GetTimestamp();
            TimeSpan totalCpuTime = TimeSpan.FromTicks((long)(kernelTime.ULong + userTime.ULong));

            TimeSpan deltaTime = Stopwatch.GetElapsedTime(_lastTimeStamp, now);
            TimeSpan deltaCpuTime = totalCpuTime - _lastTotalCpuTime;

            _lastTimeStamp = now;
            _lastTotalCpuTime = totalCpuTime;

            if (_isFirstCpuUsageSample)
            {
                _isFirstCpuUsageSample = false;
                return 0; // There is no delta on the first call
            }

            if (deltaTime.Ticks <= 0)
                return 0;
            return Math.Clamp((double)deltaCpuTime.Ticks / deltaTime.Ticks / CpuInfo.LogicalProcessorCount, 0, 1);
        }

        public bool ApplyMask(LogicalProcessorMask mask)
        {
            // Clear the previous mask first if the MaskType has changed
            bool isCleared = true;
            if (_previousMaskType != mask.MaskType)
            {
                isCleared = _previousMaskType switch
                {
                    MaskApplyType.CPUSet => ClearCpuSet(),
                    MaskApplyType.Affinity => ClearAffinity(),
                    _ => true,
                };
            }

            _previousMaskType = mask.MaskType;
            return mask.MaskType switch
            {
                MaskApplyType.NoMask => isCleared,
                MaskApplyType.CPUSet => ApplyCpuSet(mask),
                MaskApplyType.Affinity => ApplyAffinity(mask),
                _ => throw new NotImplementedException(),
            };
        }

        public bool ReapplyMask(LogicalProcessorMask mask)
        {
            if (_previousMaskType != mask.MaskType)
                return true;

            bool[]? actualMask = mask.MaskType switch
            {
                MaskApplyType.CPUSet => GetCpuSetMask(),
                MaskApplyType.Affinity => GetAffinityMask(),
                _ => throw new NotImplementedException(),
            };

            if (actualMask is null)
                return false;
            if (actualMask.SequenceEqual(mask.BoolMask))
                return true;
            return ApplyMask(mask);
        }

        private bool ApplyCpuSet(LogicalProcessorMask mask)
        {
            // Get an array of active CPU Set Ids for this mask
            List<uint> cpuSetIds = [];
            for (int i = 0; i < mask.BoolMask.Count; ++i)
            {
                if (!mask.BoolMask[i])
                    continue;

                if (_logicalProcessorToSetId.TryGetValue(i, out uint cpuSetId))
                    cpuSetIds.Add(cpuSetId);
                else
                    WindowLogger.Write($"WARNING: Unable to include '{CpuInfo.LogicalProcessorNames[i]}' in Core Mask. It does not have a CPU Set ID");
            }

            return SetCpuSets(cpuSetIds.ToArray(), $"Applied CPU Set '{mask.Name}' to", "apply CPU Set to");
        }

        private bool ClearCpuSet()
        {
            return SetCpuSets(null, "Cleared CPU Set of", "clear CPU Set of");
        }

        private bool SetCpuSets(uint[]? cpuSetIds, string successMessage, string failedAction)
        {
            if (!TryOpenProcess(ref _setLimitedInfoHandle, ProcessAccessFlags.PROCESS_SET_LIMITED_INFORMATION))
                return false;

            bool success = NativeMethods.SetProcessDefaultCpuSets(_setLimitedInfoHandle, cpuSetIds, (uint)(cpuSetIds?.Length ?? 0));
            return LogResult(success, successMessage, failedAction);
        }

        private bool ApplyAffinity(LogicalProcessorMask mask)
        {
            UIntPtr bitMask = 0;
            for (int i = 0; i < mask.BoolMask.Count; ++i)
            {
                if (mask.BoolMask[i])
                    bitMask |= (UIntPtr)1 << i;
            }

            return SetAffinity(bitMask, $"Applied Affinity '{mask.Name}' to", "apply Affinity to");
        }

        private bool ClearAffinity()
        {
            UIntPtr allMask = UIntPtr.MaxValue >> (UIntPtr.Size * 8 - CpuInfo.LogicalProcessorCount);
            return SetAffinity(allMask, "Cleared Affinity of", "clear Affinity of");
        }

        private bool SetAffinity(UIntPtr bitMask, string successMessage, string failedAction)
        {
            if (!TryOpenProcess(ref _setInfoHandle, ProcessAccessFlags.PROCESS_SET_INFORMATION))
                return false;

            bool success = NativeMethods.SetProcessAffinityMask(_setInfoHandle, bitMask);
            return LogResult(success, successMessage, failedAction);
        }

        /// <summary>
        /// Log the result of the native call that was just made
        /// </summary>
        private bool LogResult(bool success, string successMessage, string failedAction)
        {
            if (success)
                WindowLogger.Write($"{successMessage} '{_executableName}'");
            else
                LogLastWin32Error(failedAction, "Likely due to anti-cheat");
            return success;
        }

        private void LogLastWin32Error(string failedAction, string otherwiseHint = "")
        {
            int error = Marshal.GetLastWin32Error();
            string hint = error == ERROR_ACCESS_DENIED && !Environment.IsPrivilegedProcess ? "Try restarting CPU Set Setter as Admin" : otherwiseHint;
            WindowLogger.Write($"ERROR: Could not {failedAction} '{_executableName}': {new Win32Exception(error).Message} {hint}".TrimEnd());
        }

        /// <summary>
        /// Open the process with the requested access, unless this was already done (or attempted) before
        /// </summary>
        private bool TryOpenProcess([NotNull] ref SafeProcessHandle? handle, ProcessAccessFlags access)
        {
            if (handle is null)
            {
                handle = NativeMethods.OpenProcess(access, false, _pid);
                if (handle.IsInvalid)
                    LogLastWin32Error("open process");
            }
            return !handle.IsInvalid;
        }

        /// <returns>The mask of the CPU Set that is currently applied to the process, or null when it couldn't be retrieved</returns>
        private bool[]? GetCpuSetMask()
        {
            if (_queryLimitedInfoHandle.IsInvalid)
                return null;

            uint[] cpuSetIds = new uint[_logicalProcessorToSetId.Count];
            uint idCount = 0;
            if (!NativeMethods.GetProcessDefaultCpuSets(_queryLimitedInfoHandle, cpuSetIds, (uint)cpuSetIds.Length, ref idCount))
                return null;

            bool[] result = new bool[CpuInfo.LogicalProcessorCount];
            foreach (uint cpuSetId in cpuSetIds.AsSpan(0, (int)idCount))
            {
                if (_setIdToLogicalProcessor.TryGetValue(cpuSetId, out int logicalProcessor))
                    result[logicalProcessor] = true;
            }
            return result;
        }

        /// <returns>The mask of the Affinity that is currently applied to the process, or null when it couldn't be retrieved</returns>
        private bool[]? GetAffinityMask()
        {
            if (_queryLimitedInfoHandle.IsInvalid)
                return null;

            UIntPtr bitMaskProcess = 0;
            UIntPtr bitMaskSystem = 0;
            if (!NativeMethods.GetProcessAffinityMask(_queryLimitedInfoHandle, ref bitMaskProcess, ref bitMaskSystem) || bitMaskProcess == 0)
                return null;

            bool[] result = new bool[CpuInfo.LogicalProcessorCount];
            for (int i = 0; i < result.Length; ++i)
            {
                result[i] = (bitMaskProcess & ((UIntPtr)1 << i)) != 0;
            }
            return result;
        }

        /// <summary>
        /// Get the CPU Set Id of each logical processor 
        /// </summary>
        private static Dictionary<int, uint> GetCpuSetIdPerLogicalProcessor()
        {
            uint bufferLength = 0;
            if (!NativeMethods.GetSystemCpuSetInformation(IntPtr.Zero, 0, ref bufferLength, new(), 0))
            {
                int error = Marshal.GetLastWin32Error();
                if (error != ERROR_INSUFFICIENT_BUFFER)
                    throw new Win32Exception(error);
            }

            Dictionary<int, uint> cpuSets = [];
            // Create the buffer and get the CPU Set information
            IntPtr buffer = Marshal.AllocHGlobal((int)bufferLength);
            try
            {
                if (!NativeMethods.GetSystemCpuSetInformation(buffer, bufferLength, ref bufferLength, new(), 0))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }

                IntPtr current = buffer;
                IntPtr bufferEnd = buffer + (IntPtr)bufferLength;
                while (current < bufferEnd)
                {
                    SYSTEM_CPU_SET_INFORMATION item = Marshal.PtrToStructure<SYSTEM_CPU_SET_INFORMATION>(current);

                    if (item.Type != CPU_SET_INFORMATION_TYPE.CpuSetInformation)
                    {
                        throw new InvalidCastException("Invalid data type encountered; aborting");
                    }

                    cpuSets.Add(item.LogicalProcessorIndex, item.Id);

                    current += (IntPtr)item.Size;
                }
                return cpuSets;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        public void Dispose()
        {
            _queryLimitedInfoHandle.Dispose();
            _setLimitedInfoHandle?.Dispose();
            _setInfoHandle?.Dispose();
        }
    }
}
