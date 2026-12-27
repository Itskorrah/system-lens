using System.Windows.Controls;
using System.Windows.Input;
using SystemLens.App.ViewModels;

namespace SystemLens.App.Views;

public partial class AppsPage : UserControl
{
    public AppsPage() => InitializeComponent();

    /// <summary>Space ticks the current row, so the keyboard does not have to reach the small box.</summary>
    private void OnUpdateKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.OriginalSource is not CheckBox && DataContext is AppsViewModel { CurrentUpdate: { } row })
        {
            row.IsSelected = !row.IsSelected;
            e.Handled = true;
        }
    }
}
