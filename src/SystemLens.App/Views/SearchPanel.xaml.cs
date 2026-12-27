using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SystemLens.App.ViewModels;

namespace SystemLens.App.Views;

public partial class SearchPanel : UserControl
{
    public SearchPanel()
    {
        InitializeComponent();
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Box.Focus());
            }
        };
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var search = (SearchViewModel)DataContext;
        switch (e.Key)
        {
            case Key.Down: search.Move(1); break;
            case Key.Up: search.Move(-1); break;
            case Key.Enter: search.Accept(); break;
            default: return;
        }

        e.Handled = true;
    }

    private void OnClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is System.Windows.FrameworkElement { DataContext: SearchResult })
        {
            ((SearchViewModel)DataContext).Accept();
        }
    }
}
