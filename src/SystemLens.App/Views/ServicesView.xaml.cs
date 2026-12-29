using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SystemLens.App.ViewModels;

namespace SystemLens.App.Views;

public partial class ServicesView : UserControl
{
    public ServicesView()
    {
        InitializeComponent();
        Table.SelectionChanged += (_, _) => AboutScroll.ScrollToTop();
    }

    /// <summary>The menu is about the row under the pointer.</summary>
    private void OnRightClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Table, (DependencyObject)e.OriginalSource) is DataGridRow { Item: ServiceRow row } && DataContext is ServicesViewModel model)
        {
            model.Selected = row;
        }
    }

    private void OnMenu(object sender, ContextMenuEventArgs e) => e.Handled = DataContext is not ServicesViewModel { HasSelection: true };
}
