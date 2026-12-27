using System.Windows.Controls;
using SystemLens.App.Controls;
using SystemLens.App.ViewModels;

namespace SystemLens.App.Views;

public partial class ChangesPage : UserControl
{
    public ChangesPage()
    {
        InitializeComponent();
        TableKeys.KeepSelectionInView(Table);

        // The table keeps most of the room, and the explanation scrolls when it is longer. In a low window the picture of the days makes way.
        SizeChanged += (_, e) =>
        {
            DetailPart.MaxHeight = e.NewSize.Height * (e.NewSize.Height < 600 ? 0.34 : 0.42);
            StripPart.Visibility = e.NewSize.Height < 600 ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
        };
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is ChangesViewModel page)
            {
                page.PropertyChanged += (_, change) =>
                {
                    if (change.PropertyName == nameof(ChangesViewModel.Current))
                    {
                        DetailScroll.ScrollToTop();
                        if (page.Current is { } row)
                        {
                            Table.ScrollIntoView(row);
                        }
                    }
                };
            }
        };
    }
}
