using Microsoft.Win32;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;


namespace CPUSetSetter.Platforms
{
    public class CpuInfoWindows : ICpuInfo
    {
        private const int ERROR_GEN_FAILURE = 31;
        private static readonly int MaxLogicalProcessors = UIntPtr.Size * 8; // The amount that fits in a processor group

        public Manufacturer Manufacturer { get; }

        public IReadOnlyList<string> LogicalProcessorNames { get; }

        public IReadOnlyList<(string name, List<bool> boolMask)> DefaultLogicalProcessorMasks { get; }

        public bool DieDetectionFailed { get; private set; } = false;

        private readonly List<ProcessorRelationship> _coreRelations;
        private readonly bool _hasPECores;
        private readonly bool _hasPELPECores; // Performance, Efficient and Low-Power Efficient

        /// <exception cref="UnsupportedCpu"></exception>
        public CpuInfoWindows()
        {
            int cpuCount = GetProcessorInfo(LOGICAL_PROCESSOR_RELATIONSHIP.RelationProcessorPackage, ReadProcessorRelationship).Count;
            if (cpuCount != 1)
                throw new UnsupportedCpu($"Only single CPU systems are supported. {cpuCount} detected.");

            // Get information about the cores, like if they have SMT or are P/E cores
            _coreRelations = GetProcessorInfo(LOGICAL_PROCESSOR_RELATIONSHIP.RelationProcessorCore, ReadProcessorRelationship);
            int groupCount = _coreRelations.Select(core => core.Group).Distinct().Count();
            if (groupCount != 1)
            {
                throw new UnsupportedCpu($"Only systems with a single processor group are supported. {groupCount} detected.\n" +
                    "(Do you have more than 64 CPU threads/logical cores?)");
            }

            int highestEfficiencyClass = _coreRelations.Max(core => core.EfficiencyClass);
            _hasPECores = highestEfficiencyClass == 1;
            _hasPELPECores = highestEfficiencyClass == 2;

            Manufacturer = GetManufacturer();
            LogicalProcessorNames = GetLogicalProcessorNames();
            DefaultLogicalProcessorMasks = GetDefaultLogicalProcessorMasks();
        }

        private static Manufacturer GetManufacturer()
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            string name = key?.GetValue("ProcessorNameString") as string ?? string.Empty;
            string manufacturer = key?.GetValue("VendorIdentifier") as string ?? string.Empty;

            if (name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || manufacturer.Contains("AMD", StringComparison.OrdinalIgnoreCase))
                return Manufacturer.AMD;
            else if (name.Contains("Intel", StringComparison.OrdinalIgnoreCase) || manufacturer.Contains("Intel", StringComparison.OrdinalIgnoreCase))
                return Manufacturer.Intel;
            else
                return Manufacturer.Other;
        }

        private List<string> GetLogicalProcessorNames()
        {
            List<string> logicalProcessorNames = [];
            // Go over each logical processor, find what core it belongs to and if there should be any prefix/suffix to the name
            for (int logicalProcessorsNum = 0; logicalProcessorsNum < MaxLogicalProcessors; ++logicalProcessorsNum)
            {
                UIntPtr logicalProcessorMask = (UIntPtr)1 << logicalProcessorsNum;
                int coreNum = _coreRelations.FindIndex(core => (core.Affinity & logicalProcessorMask) != 0);
                if (coreNum == -1)
                {
                    break;
                }

                // Prefix with P- or E- on Intel
                string prefix = string.Empty;
                if (Manufacturer == Manufacturer.Intel && _hasPECores)
                {
                    prefix = _coreRelations[coreNum].EfficiencyClass >= 1 ? "P-" : "E-";
                }

                // Suffix with T0 or T1 if it is an SMT/HT core
                string suffix = string.Empty;
                if (_coreRelations[coreNum].IsSMT)
                {
                    // Count what logical processor number this is on this core
                    int logicalProcessorIndexOnCore = 0;
                    for (int i = 0; i < logicalProcessorsNum; ++i)
                    {
                        UIntPtr checkMask = (UIntPtr)1 << i;
                        logicalProcessorIndexOnCore += (_coreRelations[coreNum].Affinity & checkMask) > 0 ? 1 : 0;
                    }
                    suffix = $" T{logicalProcessorIndexOnCore}";
                }

                logicalProcessorNames.Add($"{prefix}Core {coreNum}{suffix}");
            }

            return logicalProcessorNames;
        }

        private List<(string name, List<bool> boolMask)> GetDefaultLogicalProcessorMasks()
        {
            List<(string name, List<bool> boolMask)> defaultMasks = [];

            // Add a P-Cores and E-Cores default core mask for supported Intel CPUs
            if (Manufacturer == Manufacturer.Intel && (_hasPECores || _hasPELPECores))
            {
                UIntPtr pMask = 0;
                UIntPtr eMask = 0;
                UIntPtr lpeMask = 0;
                int pClass = _hasPELPECores ? 2 : 1;
                int eClass = _hasPELPECores ? 1 : 0;
                foreach (ProcessorRelationship core in _coreRelations)
                {
                    if (core.EfficiencyClass == pClass)
                        pMask |= core.Affinity;
                    else if (core.EfficiencyClass == eClass)
                        eMask |= core.Affinity;
                    else if (core.EfficiencyClass == 0)
                        lpeMask |= core.Affinity;
                }
                defaultMasks.Add(("P-Cores", BitMaskToBoolMask(pMask, LogicalProcessorNames.Count)));
                defaultMasks.Add(("E-Cores", BitMaskToBoolMask(eMask, LogicalProcessorNames.Count)));
                if (_hasPELPECores)
                    defaultMasks.Add(("LPE-Cores", BitMaskToBoolMask(lpeMask, LogicalProcessorNames.Count)));
            }

            // Add CCD default core masks for multi-CCD CPUs
            List<ProcessorRelationship> dieRelations = GetDieRelationships();
            if (dieRelations.Count >= 2)
            {
                List<CacheRelationship> l3Caches = GetProcessorInfo(LOGICAL_PROCESSOR_RELATIONSHIP.RelationCache, ReadCacheRelationship)
                    .Where(cache => cache.Level == 3).ToList();

                // Get the L3 cache size for each Die
                List<long> cachePerDie = dieRelations.Select(die =>
                    l3Caches.Where(cache => cache.Affinity == die.Affinity)
                    .Sum(cache => cache.CacheSize)
                ).ToList();

                long minDieCacheSize = cachePerDie.Min();

                // Split the Cache from the Freq dies if there are any
                List<ProcessorRelationship> cacheDies = dieRelations.Zip(cachePerDie, (die, cacheSize) => (die, cacheSize))
                    .Where(item => item.cacheSize > minDieCacheSize * 2)
                    .Select(item => item.die).ToList();

                // If there are no dies with extra cache, every die will be in the freqDies list
                List<ProcessorRelationship> freqDies = dieRelations.Where(die => !cacheDies.Contains(die)).ToList();

                // Add the Cache dies, if there are any
                for (int i = 0; i < cacheDies.Count; ++i)
                {
                    string maskName = "Cache";
                    if (cacheDies.Count >= 2)
                        maskName += i.ToString(CultureInfo.InvariantCulture);
                    defaultMasks.Add((maskName, BitMaskToBoolMask(cacheDies[i].Affinity, LogicalProcessorNames.Count)));
                }

                // Add the remaining dies, calling them Freq if there were any Cache dies
                for (int i = 0; i < freqDies.Count; ++i)
                {
                    string maskName = cacheDies.Count >= 1 ? "Freq" : "CCD";
                    if (freqDies.Count >= 2)
                        maskName += i.ToString(CultureInfo.InvariantCulture);
                    defaultMasks.Add((maskName, BitMaskToBoolMask(freqDies[i].Affinity, LogicalProcessorNames.Count)));
                }
            }

            // Add no SMT masks for any default mask
            List<(string name, List<bool> boolMask)> result = [];
            string noSMTSuffix = Manufacturer == Manufacturer.Intel ? " no HT" : " no SMT";
            bool hasStripped;
            foreach (var defaultMask in defaultMasks)
            {
                result.Add(defaultMask);
                List<bool> noSMTMask = StripSMT(defaultMask.boolMask, out hasStripped);
                if (hasStripped)
                    result.Add((defaultMask.name + noSMTSuffix, noSMTMask));
            }

            List<bool> allNoSMTMask = StripSMT(Enumerable.Repeat(true, LogicalProcessorNames.Count).ToList(), out hasStripped);
            if (hasStripped)
                result.Add(("All" + noSMTSuffix, allNoSMTMask));

            return result;
        }

        private static List<bool> BitMaskToBoolMask(UIntPtr mask, int maskLength)
        {
            if (maskLength > MaxLogicalProcessors)
                throw new ArgumentException($"maskLength cannot be greater than {MaxLogicalProcessors} (the bit size of UIntPtr)");

            return Enumerable.Range(0, maskLength).Select(i => (mask & ((UIntPtr)1 << i)) != 0).ToList();
        }

        /// <summary>
        /// Returns the given boolMask with any SMT processors set to false
        /// </summary>
        private List<bool> StripSMT(List<bool> boolMask, out bool hasStripped)
        {
            List<bool> boolMaskNoSMT = [];
            hasStripped = false;
            for (int i = 0; i < boolMask.Count; ++i)
            {
                bool isSMTLogicalProcessor = LogicalProcessorNames[i][^2] == 'T' && LogicalProcessorNames[i][^1] != '0';
                if (boolMask[i] && isSMTLogicalProcessor)
                    hasStripped = true;
                boolMaskNoSMT.Add(boolMask[i] && !isSMTLogicalProcessor);
            }
            return boolMaskNoSMT;
        }

        private List<ProcessorRelationship> GetDieRelationships()
        {
            try
            {
                return GetProcessorInfo(LOGICAL_PROCESSOR_RELATIONSHIP.RelationProcessorDie, ReadProcessorRelationship);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_GEN_FAILURE)
            {
                // RelationProcessorDie is not implemented on this system (probably Windows 10). Skip the Die detection
                DieDetectionFailed = true;
                return [];
            }
        }

        /// <summary>
        /// Get every block of information of the given relationship type
        /// </summary>
        /// <param name="readBlock">Reads the information from the memory address of a block</param>
        private static List<T> GetProcessorInfo<T>(LOGICAL_PROCESSOR_RELATIONSHIP relationship, Func<IntPtr, T> readBlock)
        {
            // Get the required buffer length to receive the processor information
            uint length = 0;
            NativeMethods.GetLogicalProcessorInformationEx(relationship, IntPtr.Zero, ref length);

            // Create the buffer and get the processor information
            IntPtr buffer = Marshal.AllocHGlobal((int)length);
            try
            {
                if (!NativeMethods.GetLogicalProcessorInformationEx(relationship, buffer, ref length))
                    throw new Win32Exception(Marshal.GetLastWin32Error());

                return ReadProcessorInfoBuffer(relationship, buffer, length, readBlock);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static List<T> ReadProcessorInfoBuffer<T>(LOGICAL_PROCESSOR_RELATIONSHIP relationship, IntPtr buffer, uint bufferLength, Func<IntPtr, T> readBlock)
        {
            List<T> result = [];
            IntPtr current = buffer;
            long remaining = bufferLength;
            int headerSize = Marshal.SizeOf<SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX_Header>();
            int minimumBlockSize = headerSize + Marshal.SizeOf<PROCESSOR_RELATIONSHIP>();
            while (remaining >= headerSize)
            {
                // Make sure that the sizes and received relationship are all as expected
                SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX_Header header = Marshal.PtrToStructure<SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX_Header>(current);
                if (header.Size < minimumBlockSize || header.Size > remaining)
                    throw new InvalidCastException("Invalid block size encountered; aborting");
                if (header.Relationship != relationship)
                    throw new InvalidCastException("Invalid data type encountered; aborting");

                result.Add(readBlock(current + headerSize));
                current += (IntPtr)header.Size;
                remaining -= header.Size;
            }
            return result;
        }

        private static ProcessorRelationship ReadProcessorRelationship(IntPtr address)
        {
            PROCESSOR_RELATIONSHIP relation = Marshal.PtrToStructure<PROCESSOR_RELATIONSHIP>(address);
            // The group affinity masks come right after the PROCESSOR_RELATIONSHIP structure
            List<GROUP_AFFINITY> affinities = ReadGroupAffinities(address + Marshal.SizeOf<PROCESSOR_RELATIONSHIP>(), relation.GroupCount);
            return new(relation.Flags == 1, relation.EfficiencyClass, affinities);
        }

        private static CacheRelationship ReadCacheRelationship(IntPtr address)
        {
            CACHE_RELATIONSHIP relation = Marshal.PtrToStructure<CACHE_RELATIONSHIP>(address);
            // The group affinity masks come right after the CACHE_RELATIONSHIP structure
            List<GROUP_AFFINITY> affinities = ReadGroupAffinities(address + Marshal.SizeOf<CACHE_RELATIONSHIP>(), relation.GroupCount);
            return new(relation.Level, relation.CacheSize, affinities);
        }

        /// <summary>
        /// Read the GROUP_AFFINITY GroupMask[GroupCount] array at a given memory address
        /// </summary>
        private static List<GROUP_AFFINITY> ReadGroupAffinities(IntPtr address, int groupCount)
        {
            int affinitySize = Marshal.SizeOf<GROUP_AFFINITY>();
            return Enumerable.Range(0, groupCount)
                .Select(i => Marshal.PtrToStructure<GROUP_AFFINITY>(address + i * affinitySize)).ToList();
        }


        private class ProcessorRelationship
        {
            /// <summary>
            /// Whether this physical core has more than one logical processor (only set on RelationProcessorCore)
            /// </summary>
            public bool IsSMT { get; }

            /// <summary>
            /// The efficiency class of this core, where a higher number means the core has more performance (only set on RelationProcessorCore)
            /// </summary>
            public int EfficiencyClass { get; }

            /// <summary>
            /// The processor group of the logical processors in this relationship
            /// </summary>
            public int Group { get; }

            /// <summary>
            /// Affinity mask of which logical processors in the group are part of this relationship
            /// </summary>
            public UIntPtr Affinity { get; }

            public ProcessorRelationship(bool isSMT, int efficiencyClass, List<GROUP_AFFINITY> affinities)
            {
                IsSMT = isSMT;
                EfficiencyClass = efficiencyClass;
                Group = affinities[0].Group;
                Affinity = affinities[0].Mask;
            }
        }

        private class CacheRelationship
        {
            /// <summary>
            /// The level of the cache
            /// </summary>
            public int Level { get; }

            /// <summary>
            /// The size of the cache
            /// </summary>
            public uint CacheSize { get; }

            /// <summary>
            /// Affinity mask of which logical processors have access to this cache
            /// </summary>
            public UIntPtr Affinity { get; }

            public CacheRelationship(int level, uint cacheSize, List<GROUP_AFFINITY> affinities)
            {
                Level = level;
                CacheSize = cacheSize;
                Affinity = affinities[0].Mask;
            }
        }
    }
}
