using System.Windows.Controls;
using SystemLens.App.Controls;

namespace SystemLens.App.Views;

public partial class PackageCachesView : UserControl
{
    public PackageCachesView()
    {
        InitializeComponent();
        TableKeys.HideWhenNarrow(CacheTable, 760, PlaceColumn);
        TableKeys.KeepSelectionInView(CacheTable);
    }
}
