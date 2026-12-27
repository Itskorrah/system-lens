using System.Windows.Controls;
using SystemLens.App.Controls;

namespace SystemLens.App.Views;

public partial class AppListsView : UserControl
{
    public AppListsView()
    {
        InitializeComponent();
        TableKeys.HideWhenNarrow(ListTable, 640, PackageColumn);
    }
}
