using System.Windows.Controls;
using SystemLens.App.Controls;

namespace SystemLens.App.Views;

public partial class PreinstalledView : UserControl
{
    public PreinstalledView()
    {
        InitializeComponent();
        TableKeys.HideWhenNarrow(OfferedTable, 640, OfferedMakerColumn);
        TableKeys.HideWhenNarrow(LeftOutTable, 640, LeftOutMakerColumn);
        TableKeys.HideWhenNarrow(RemovedTable, 640, RemovedMakerColumn);
    }
}
