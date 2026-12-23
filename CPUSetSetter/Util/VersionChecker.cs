using CommunityToolkit.Mvvm.ComponentModel;
using CPUSetSetter.Config.Models;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Windows;


namespace CPUSetSetter.Util
{
    /// <summary>
    /// Check for a new GitHub Release on every app start, and once every 24 hours (for those no-reboot monkeys out there)
    /// </summary>
    public partial class VersionChecker : ObservableObject
    {
        private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
        private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromMinutes(1);
        private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromHours(1);

        public static VersionChecker Instance { get; } = new();

        // The app version is only set in Releases. During development it will be the default 1.0.0.0
        private static readonly Version DevVersion = new(1, 0, 0, 0);

        [ObservableProperty]
        private bool _newVersionAvailable;

        [ObservableProperty]
        private string _versionCheckState = "Version check not ran yet";

        public Version? AppVersion { get; } = Assembly.GetEntryAssembly()?.GetName().Version;

        public string VersionString
        {
            get
            {
                if (AppVersion is not null)
                {
                    if (AppVersion == DevVersion)
                        return "Dev";
                    return $"v{AppVersion}";
                }
                return "unknown";
            }
        }

        public void RunVersionChecker(CancellationToken cancellationToken)
        {
            if (AppVersion is not null)
            {
                if (AppVersion == DevVersion)
                    VersionCheckState = "Version check disabled (Dev)";
                else
                    _ = Task.Run(() => RunUpdateChecker(cancellationToken)); // Only run the update checker when this app is properly versioned
            }
        }

        public static void OpenLatestReleasePage()
        {
            try
            {
                using Process? process = Process.Start(new ProcessStartInfo { FileName = "https://github.com/SimonvBez/CPUSetSetter/releases/latest", UseShellExecute = true });
            }
            catch (Exception ex)
            {
                WindowLogger.Write($"Unable to open the Release page: {ex.Message}");
            }
        }

        partial void OnNewVersionAvailableChanged(bool value)
        {
            if (!value)
                return;

            WindowLogger.Write("A new version of CPU Set Setter is available on GitHub!");

            if (AppConfig.Instance.ShowUpdatePopup)
            {
                App.Current.Dispatcher.InvokeAsync(() =>
                {
                    MessageBoxResult result = MessageBox.Show(
                        "A new version of CPU Set Setter is available!\n" +
                        "Would you like to open the Release page now?\n" +
                        "(Sorry, self-updaters are hard)\n\n" +
                        "(This popup can be disabled in the Settings tab)",
                        "New CPU Set Setter update available",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Information);

                    if (result == MessageBoxResult.Yes)
                    {
                        OpenLatestReleasePage();
                    }
                });
            }
        }

        private async Task RunUpdateChecker(CancellationToken cancellationToken)
        {
            try
            {
                TimeSpan retryDelay = FirstRetryDelay;
                while (true)
                {
                    TimeSpan nextCheckDelay = CheckInterval;
                    try
                    {
                        string latestReleaseTag = await GetLatestReleaseTag(cancellationToken);
                        if (Version.Parse(latestReleaseTag.TrimStart('v')) > AppVersion!)
                        {
                            NewVersionAvailable = true;
                            VersionCheckState = $"A new version is available! ({latestReleaseTag})";
                            return;
                        }
                        VersionCheckState = "Currently up-to-date";
                        retryDelay = FirstRetryDelay;
                    }
                    catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                    {
                        VersionCheckState = "Version check failed";
                        // Retry sooner if there was no response, as there might not have been an internet connection (yet)
                        if (ex is HttpRequestException { StatusCode: null } or TaskCanceledException)
                        {
                            nextCheckDelay = retryDelay;
                            retryDelay = TimeSpan.FromTicks(Math.Min(retryDelay.Ticks * 2, MaxRetryDelay.Ticks));
                        }
                    }

                    await Task.Delay(nextCheckDelay, cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
                // Application shutdown is expected.
            }
        }

        private static async Task<string> GetLatestReleaseTag(CancellationToken cancellationToken)
        {
            using HttpClient client = new();
            // GitHub API requires a User-Agent header
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CPUSetSetterUpdateChecker", "1.0"));

            string json = await client.GetStringAsync("https://api.github.com/repos/SimonvBez/CPUSetSetter/releases/latest", cancellationToken);
            using JsonDocument document = JsonDocument.Parse(json);
            return document.RootElement.GetProperty("tag_name").GetString() ?? throw new JsonException("The release has no tag_name");
        }
    }
}
