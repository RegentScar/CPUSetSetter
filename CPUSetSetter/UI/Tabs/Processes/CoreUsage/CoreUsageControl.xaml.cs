using CPUSetSetter.Platforms;
using CPUSetSetter.Platforms.Windows;
using CPUSetSetter.Util;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;


namespace CPUSetSetter.UI.Tabs.Processes.CoreUsage
{
    /// <summary>
    /// Shows the usage with a bar for every logical processor in the system, with a different color when a processor is parked
    /// Though technically not correct, "Core" just sounds a lot better than "logical processor"
    /// </summary>
    public partial class CoreUsageControl : UserControl
    {
        private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(1);

        private readonly List<CoreUsage> _coreUsages = CpuInfo.LogicalProcessorNames.Select(cpuName => new CoreUsage(cpuName)).ToList();
        private readonly double[] _utilities;
        private readonly bool[] _parkedStates;
        private readonly VisibleTimer _updateTimer;
        private CoreUsageSampler? _sampler;
        private bool _isUpdating;

        // DependencyProperties
        public static readonly DependencyProperty BarBackgroundProperty =
            DependencyProperty.Register(
                nameof(BarBackground),
                typeof(Brush),
                typeof(CoreUsageControl),
                new PropertyMetadata(new SolidColorBrush(Color.FromRgb(192, 192, 192))));

        public static readonly DependencyProperty BarForegroundProperty =
            DependencyProperty.Register(
                nameof(BarForeground),
                typeof(Brush),
                typeof(CoreUsageControl),
                new PropertyMetadata(new SolidColorBrush(Color.FromRgb(0, 173, 218))));

        public static readonly DependencyProperty BarBorderBrushProperty =
            DependencyProperty.Register(
                nameof(BarBorderBrush),
                typeof(Brush),
                typeof(CoreUsageControl),
                new PropertyMetadata(new SolidColorBrush(Color.FromRgb(105, 105, 105))));

        public static readonly DependencyProperty BarParkedBackgroundProperty =
            DependencyProperty.Register(
                nameof(BarParkedBackground),
                typeof(Brush),
                typeof(CoreUsageControl),
                new PropertyMetadata(new SolidColorBrush(Color.FromRgb(128, 128, 128))));

        public static readonly DependencyProperty BarParkedForegroundProperty =
            DependencyProperty.Register(
                nameof(BarParkedForeground),
                typeof(Brush),
                typeof(CoreUsageControl),
                new PropertyMetadata(new SolidColorBrush(Color.FromRgb(84, 94, 94))));

        // Properties
        public Brush BarBackground
        {
            get => (Brush)GetValue(BarBackgroundProperty);
            set => SetValue(BarBackgroundProperty, value);
        }

        public Brush BarForeground
        {
            get => (Brush)GetValue(BarForegroundProperty);
            set => SetValue(BarForegroundProperty, value);
        }

        public Brush BarBorderBrush
        {
            get => (Brush)GetValue(BarBorderBrushProperty);
            set => SetValue(BarBorderBrushProperty, value);
        }

        public Brush BarParkedBackground
        {
            get => (Brush)GetValue(BarParkedBackgroundProperty);
            set => SetValue(BarParkedBackgroundProperty, value);
        }

        public Brush BarParkedForeground
        {
            get => (Brush)GetValue(BarParkedForegroundProperty);
            set => SetValue(BarParkedForegroundProperty, value);
        }

        public CoreUsageControl()
        {
            InitializeComponent();

            coreUsagesItemsControl.ItemsSource = _coreUsages;
            _utilities = new double[_coreUsages.Count];
            _parkedStates = new bool[_coreUsages.Count];

            _updateTimer = new(this, UpdateInterval);
            _updateTimer.Tick += OnUpdateTimerTick;
        }

        private async void OnUpdateTimerTick(object? sender, EventArgs e)
        {
            if (_isUpdating)
                return; // The previous update is still busy

            _isUpdating = true;
            try
            {
                // Reading the performance counters could take a while, especially the first time
                await Task.Run(() =>
                {
                    _sampler ??= new(_coreUsages.Count);
                    _sampler.Sample(_utilities, _parkedStates);
                });

                for (int i = 0; i < _coreUsages.Count; ++i)
                {
                    _coreUsages[i].Utility = _utilities[i];
                    _coreUsages[i].IsParked = _parkedStates[i];
                }
            }
            catch (Exception ex)
            {
                WindowLogger.Write($"Unable to update the Core Usage: {ex.Message}");
                if (_sampler is null)
                    _updateTimer.Tick -= OnUpdateTimerTick; // The counters aren't available, so there is no use in trying again
            }
            finally
            {
                _isUpdating = false;
            }
        }
    }
}
