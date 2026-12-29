using System.Windows.Controls;

namespace SystemLens.App.Views;

public partial class PerformanceView : UserControl
{
    public PerformanceView()
    {
        InitializeComponent();
        PartList.SelectionChanged += (_, _) => PartScroll.ScrollToTop();
    }
}
