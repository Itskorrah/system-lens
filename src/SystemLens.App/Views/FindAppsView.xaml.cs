using System.Windows.Controls;
using SystemLens.App.Controls;

namespace SystemLens.App.Views;

public partial class FindAppsView : UserControl
{
    public FindAppsView()
    {
        InitializeComponent();
        TableKeys.HideWhenNarrow(FoundTable, 500, PackageColumn);
    }
}
