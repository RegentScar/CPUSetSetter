using System.Windows;
using System.Windows.Threading;


namespace CPUSetSetter.UI
{
    /// <summary>
    /// Periodically invokes an action on the UI thread, but only while an element can actually be seen by the user.
    /// No timer is running at all while the window is closed to the tray, minimized, or showing a different tab
    /// </summary>
    internal sealed class VisibleTimer
    {
        private readonly FrameworkElement _element;
        private readonly DispatcherTimer _timer;
        private Window? _window;

        public bool IsActive => _timer.IsEnabled;

        /// <summary>
        /// Raised when IsActive has changed. When it becomes active, this is raised after the first Tick
        /// </summary>
        public event EventHandler? IsActiveChanged;

        /// <summary>
        /// Raised immediately when the element becomes visible, and then after every interval
        /// </summary>
        public event EventHandler? Tick;

        public VisibleTimer(FrameworkElement element, TimeSpan interval)
        {
            _element = element;
            _timer = new() { Interval = interval };
            _timer.Tick += (_, _) => Tick?.Invoke(this, EventArgs.Empty);
            _element.IsVisibleChanged += (_, _) => UpdateIsActive();
        }

        private void UpdateIsActive()
        {
            if (_window is null && Window.GetWindow(_element) is Window window)
            {
                _window = window;
                _window.StateChanged += (_, _) => UpdateIsActive();
            }

            bool shouldBeActive = _element.IsVisible && _window?.WindowState != WindowState.Minimized;
            if (shouldBeActive == IsActive)
                return;

            _timer.IsEnabled = shouldBeActive;
            if (shouldBeActive)
                Tick?.Invoke(this, EventArgs.Empty);
            IsActiveChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
