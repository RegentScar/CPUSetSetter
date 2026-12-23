using System.Windows.Controls;


namespace CPUSetSetter.UI.Tabs.Masks
{
    public partial class MasksTab : Grid
    {
        public MasksTab()
        {
            DataContext = new MasksTabViewModel();
            InitializeComponent();
        }
    }
}
