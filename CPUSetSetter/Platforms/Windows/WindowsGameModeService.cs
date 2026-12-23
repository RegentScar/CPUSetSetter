using CPUSetSetter.Util;
using Microsoft.Win32;
using System.ComponentModel;
using System.Windows.Threading;


namespace CPUSetSetter.Platforms.Windows
{
    internal sealed class WindowsGameModeService : IGameModeService
    {
        private const string GameBarKey = @"Software\Microsoft\GameBar";
        private const string ValueName = "AutoGameModeEnabled";
        private const uint REG_NOTIFY_CHANGE_LAST_SET = 0x00000004;
        private const uint REG_NOTIFY_THREAD_AGNOSTIC = 0x10000000;
        private static readonly TimeSpan MissingKeyRetryInterval = TimeSpan.FromSeconds(30);

        private readonly Dispatcher _dispatcher;
        private readonly Lock _stateLock = new(); // Held while accessing the registry, so the cached state can't be overwritten by an older one
        private volatile bool _isEnabled;

        public bool IsEnabled => _isEnabled;

        public event EventHandler<GameModeStateChangedEventArgs>? StateChanged;

        public WindowsGameModeService(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher;
            RefreshState();
        }

        public bool TrySetEnabled(bool isEnabled)
        {
            try
            {
                using (_stateLock.EnterScope())
                {
                    using RegistryKey key = Registry.CurrentUser.CreateSubKey(GameBarKey);
                    key.SetValue(ValueName, isEnabled ? 1 : 0, RegistryValueKind.DWord);
                    SetCachedState(isEnabled);
                }
                return true;
            }
            catch (Exception ex)
            {
                WindowLogger.Write($"Unable to toggle Windows Game Mode: {ex.Message}");
                return false;
            }
        }

        public async Task MonitorAsync(CancellationToken cancellationToken)
        {
            try
            {
                using AutoResetEvent registryChanged = new(false);
                while (true)
                {
                    using RegistryKey? key = Registry.CurrentUser.OpenSubKey(GameBarKey);
                    if (key is null)
                    {
                        RefreshState();
                        await Task.Delay(MissingKeyRetryInterval, cancellationToken);
                        continue;
                    }

                    // Request the notification before reading the state, so a change in between isn't missed
                    int error = NativeMethods.RegNotifyChangeKeyValue(key.Handle, false,
                        REG_NOTIFY_CHANGE_LAST_SET | REG_NOTIFY_THREAD_AGNOSTIC, registryChanged.SafeWaitHandle, true);
                    if (error != 0)
                        throw new Win32Exception(error);

                    RefreshState();
                    await WaitAsync(registryChanged, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Application shutdown is expected.
            }
            catch (Exception ex)
            {
                WindowLogger.Write($"Windows Game Mode monitoring stopped unexpectedly: {ex}");
            }
        }

        /// <summary>
        /// Wait for the handle to be signaled, without occupying a thread
        /// </summary>
        private static async Task WaitAsync(WaitHandle handle, CancellationToken cancellationToken)
        {
            TaskCompletionSource signaled = new(TaskCreationOptions.RunContinuationsAsynchronously);
            RegisteredWaitHandle registration = ThreadPool.RegisterWaitForSingleObject(
                handle, (_, _) => signaled.TrySetResult(), null, Timeout.Infinite, executeOnlyOnce: true);
            try
            {
                await signaled.Task.WaitAsync(cancellationToken);
            }
            finally
            {
                registration.Unregister(null);
            }
        }

        private void RefreshState()
        {
            try
            {
                using (_stateLock.EnterScope())
                {
                    using RegistryKey? key = Registry.CurrentUser.OpenSubKey(GameBarKey);
                    SetCachedState(key?.GetValue(ValueName) is int value && value != 0);
                }
            }
            catch (Exception ex)
            {
                WindowLogger.Write($"Unable to read Windows Game Mode state: {ex.Message}");
            }
        }

        private void SetCachedState(bool isEnabled)
        {
            if (_isEnabled == isEnabled)
                return;

            _isEnabled = isEnabled;
            _dispatcher.InvokeAsync(() => StateChanged?.Invoke(this, new(isEnabled)));
        }
    }
}
