using System.Windows.Controls;


namespace CPUSetSetter.UI.Tabs.Settings
{
    /// <summary>
    /// Interaction logic for SettingsTab.xaml
    /// </summary>
    public partial class SettingsTab : StackPanel
    {
        public SettingsTab()
        {
            SettingsTabViewModel viewModel = new();
            DataContext = viewModel;
            InitializeComponent();

            Loaded += (_, _) => viewModel.RefreshAutoStartEnabled(); // Every time that the tab gets opened
        }
    }
}
