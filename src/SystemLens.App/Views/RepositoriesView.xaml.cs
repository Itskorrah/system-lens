using System.Windows.Controls;
using SystemLens.App.Controls;

namespace SystemLens.App.Views;

public partial class RepositoriesView : UserControl
{
    public RepositoriesView()
    {
        InitializeComponent();
        TableKeys.HideWhenNarrow(RepositoryTable, 900, PathColumn);
        TableKeys.HideWhenNarrow(RepositoryTable, 680, ContactColumn);
        TableKeys.KeepSelectionInView(RepositoryTable);
    }
}
