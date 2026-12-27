using System.Windows.Controls;
using SystemLens.App.Controls;

namespace SystemLens.App.Views;

public partial class AppsPage : UserControl
{
    public AppsPage()
    {
        InitializeComponent();
        TableKeys.HideWhenNarrow(InstalledTable, 700, VersionColumn, KindColumn);
        TableKeys.HideWhenNarrow(UpdatesTable, 700, UpdatePublisherColumn);
    }
}
