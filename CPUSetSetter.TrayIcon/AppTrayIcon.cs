using System.IO;


namespace CPUSetSetter.TrayIcon
{
    public class AppTrayIcon : IDisposable
    {
        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _trayMenu = new();
        private readonly Icon _icon;
        private readonly ToolStripMenuItem _gameModeItem;
        private bool _isGameModeEnabled;

        public event EventHandler? OpenClicked;
        public event EventHandler? CloseClicked;
        public event EventHandler<bool>? GameModeToggleRequested;

        public bool IsGameModeEnabled
        {
            get => _isGameModeEnabled;
            set
            {
                _isGameModeEnabled = value;
                _gameModeItem.Text = value ? "Disable Game Mode" : "Enable Game Mode";
            }
        }

        public AppTrayIcon(Stream iconStream)
        {
            _trayMenu.Items.Add("Open", null, (_, _) => OpenClicked?.Invoke(this, new()));
            _trayMenu.Items.Add(new ToolStripSeparator());

            _gameModeItem = new ToolStripMenuItem();
            IsGameModeEnabled = false; // This triggers the setter and sets the initial text
            _gameModeItem.Click += (_, _) =>
            {
                GameModeToggleRequested?.Invoke(this, !_isGameModeEnabled);
            };
            _trayMenu.Items.Add(_gameModeItem);

            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add("Close", null, (_, _) => CloseClicked?.Invoke(this, new()));
            _icon = new(iconStream);
            _trayIcon = new()
            {
                Icon = _icon,
                Visible = true,
                ContextMenuStrip = _trayMenu,
                Text = "CPU Set Setter"
            };

            // Show the app when clicking the tray icon
            _trayIcon.MouseClick += (_, e) =>
            {
                switch (e.Button)
                {
                    case MouseButtons.Left:
                        OpenClicked?.Invoke(this, new());
                        break;
                    case MouseButtons.Middle:
                        CloseClicked?.Invoke(this, new());
                        break;
                }
            };
        }

        public void Dispose()
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayMenu.Dispose();
            _icon.Dispose();
        }
    }
}
