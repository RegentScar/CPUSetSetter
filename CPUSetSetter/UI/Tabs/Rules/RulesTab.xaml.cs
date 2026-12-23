using System.Windows.Controls;


namespace CPUSetSetter.UI.Tabs.Rules
{
    public partial class RulesTab : Grid
    {
        public RulesTab()
        {
            DataContext = new RulesTabViewModel();
            InitializeComponent();
        }
    }
}
