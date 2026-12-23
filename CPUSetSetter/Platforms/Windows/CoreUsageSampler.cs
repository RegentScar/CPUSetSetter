using System.ComponentModel;


namespace CPUSetSetter.Platforms.Windows
{
    /// <summary>
    /// Reads the utility and parking state of every logical processor using a single performance counter query
    /// </summary>
    internal sealed class CoreUsageSampler : IDisposable
    {
        private const uint PDH_FMT_DOUBLE = 0x00000200;

        private readonly IntPtr _query;
        private readonly IntPtr[] _utilityCounters;
        private readonly IntPtr[]? _parkingCounters; // null when (some of) the processors don't have a Parking Status

        public CoreUsageSampler(int logicalProcessorCount)
        {
            ThrowOnError(NativeMethods.PdhOpenQueryW(null, 0, out _query));
            try
            {
                _utilityCounters = TryAddCounters("% Processor Utility", logicalProcessorCount)
                    ?? throw new Win32Exception("The Processor Utility performance counters are not available");
                _parkingCounters = TryAddCounters("Parking Status", logicalProcessorCount);
                // The utility is measured between two collections, so the first one has to be made in advance
                ThrowOnError(NativeMethods.PdhCollectQueryData(_query));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <param name="utilities">Receives the utility of each logical processor, between 0 and 1</param>
        /// <param name="parkedStates">Receives if each logical processor is parked</param>
        public void Sample(double[] utilities, bool[] parkedStates)
        {
            ThrowOnError(NativeMethods.PdhCollectQueryData(_query));
            for (int i = 0; i < _utilityCounters.Length; ++i)
            {
                utilities[i] = Math.Clamp(ReadCounter(_utilityCounters[i]) / 100, 0, 1);
                parkedStates[i] = _parkingCounters is not null && ReadCounter(_parkingCounters[i]) > 0.5; // 1.0 is parked, 0.0 is not parked
            }
        }

        private IntPtr[]? TryAddCounters(string counterName, int logicalProcessorCount)
        {
            IntPtr[] counters = new IntPtr[logicalProcessorCount];
            for (int i = 0; i < counters.Length; ++i)
            {
                // The English names work regardless of the language of Windows
                if (NativeMethods.PdhAddEnglishCounterW(_query, $@"\Processor Information(0,{i})\{counterName}", 0, out counters[i]) != 0)
                    return null;
            }
            return counters;
        }

        /// <returns>The current value, or 0 when there is no valid value (yet)</returns>
        private static double ReadCounter(IntPtr counter)
        {
            uint error = NativeMethods.PdhGetFormattedCounterValue(counter, PDH_FMT_DOUBLE, 0, out PDH_FMT_COUNTERVALUE value);
            return error == 0 ? value.DoubleValue : 0;
        }

        private static void ThrowOnError(uint error)
        {
            if (error != 0)
                throw new Win32Exception($"Performance counter query failed with status 0x{error:X8}");
        }

        public void Dispose()
        {
            NativeMethods.PdhCloseQuery(_query);
        }
    }
}
