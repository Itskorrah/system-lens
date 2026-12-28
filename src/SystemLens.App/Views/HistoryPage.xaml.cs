using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SystemLens.App.ViewModels;

namespace SystemLens.App.Views;

public partial class HistoryPage : UserControl
{
    public HistoryPage() => InitializeComponent();

    /// <summary>Goes on with the first of the older changes, because the button moves down or disappears.</summary>
    private void OnShowOlder(object sender, RoutedEventArgs e)
    {
        int next = RunList.Items.Count;
        ((HistoryViewModel)DataContext).ShowOlder();
        RunList.UpdateLayout();
        (RunList.ItemContainerGenerator.ContainerFromIndex(next) as FrameworkElement)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }
}
