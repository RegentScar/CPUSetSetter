namespace CPUSetSetter.Platforms
{
    /// <summary>
    /// Provides information on the system's CPU. It analyzes the core/die structure of the CPU.
    /// It uses this information to provide a list of names for each logical processor, and a collection of default masks that may be common in use.
    /// </summary>
    public static class CpuInfo
    {
        private static ICpuInfo? _default;

        public static Manufacturer Manufacturer => Default.Manufacturer;

        public static IReadOnlyList<string> LogicalProcessorNames => Default.LogicalProcessorNames;

        public static int LogicalProcessorCount => Default.LogicalProcessorNames.Count;

        public static IReadOnlyList<(string name, List<bool> boolMask)> DefaultLogicalProcessorMasks => Default.DefaultLogicalProcessorMasks;

        public static bool DieDetectionFailed => Default.DieDetectionFailed;

#if WINDOWS
        /// <exception cref="UnsupportedCpu">Thrown on first use when the CPU is not supported</exception>
        public static ICpuInfo Default => _default ??= new CpuInfoWindows();
#endif
    }

    public interface ICpuInfo
    {
        Manufacturer Manufacturer { get; }
        IReadOnlyList<string> LogicalProcessorNames { get; }
        IReadOnlyList<(string name, List<bool> boolMask)> DefaultLogicalProcessorMasks { get; }
        bool DieDetectionFailed { get; }
    }

    public enum Manufacturer
    {
        Intel,
        AMD,
        Other
    }

    public class UnsupportedCpu : Exception
    {
        public UnsupportedCpu(string message) : base(message) { }
    }
}
