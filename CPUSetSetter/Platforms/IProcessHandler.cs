using CPUSetSetter.Config.Models;


namespace CPUSetSetter.Platforms
{
    public interface IProcessHandler : IDisposable
    {
        /// <summary>
        /// Get the CPU usage of the process
        /// </summary>
        /// <returns>Between 0 and 1 on success. -1 on fail</returns>
        double GetCpuUsage();

        /// <returns>true if the mask was applied successfully</returns>
        bool ApplyMask(LogicalProcessorMask mask);

        /// <summary>
        /// Apply the mask again if it was changed externally
        /// </summary>
        /// <returns>false if the current mask couldn't be read or applied again</returns>
        bool ReapplyMask(LogicalProcessorMask mask);
    }
}
