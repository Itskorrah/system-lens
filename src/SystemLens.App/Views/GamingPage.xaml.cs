using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SystemLens.App.Controls;
using SystemLens.App.ViewModels;

namespace SystemLens.App.Views;

public partial class GamingPage : UserControl
{
    public GamingPage()
    {
        InitializeComponent();
        TableKeys.HideWhenNarrow(Table, 740, LengthColumn, StutterColumn);
        TableKeys.HideWhenNarrow(Table, 620, LimitColumn); // Said below the table for the chosen session.
        TableKeys.KeepSelectionInView(Table);
        Head.SizeChanged += (_, _) => ShareHeight();
        SizeChanged += (_, e) =>
        {
            ShareHeight();
            Hint.Visibility = e.NewSize.Width < 800 ? Visibility.Collapsed : Visibility.Visible; // The same is said once a recording runs.
        };
        NameBox.LostKeyboardFocus += (_, _) => SaveName();
        NameBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                SaveName();
                e.Handled = true;
            }
        };
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is GamingViewModel page)
            {
                page.PropertyChanged += (_, change) =>
                {
                    if (change.PropertyName == nameof(GamingViewModel.Current))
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

    /// <summary>The detail scrolls, so it gives way until the table can show three rows.</summary>
    private void ShareHeight()
    {
        const double titleAndTabs = 108;
        double left = ActualHeight - titleAndTabs - Head.ActualHeight - Table.Margin.Top - Table.MinHeight;
        DetailPart.MaxHeight = Math.Max(120, Math.Min(left, ActualHeight * (ActualHeight < 600 ? 0.42 : 0.56)));
    }

    private void SaveName()
    {
        NameBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        (DataContext as GamingViewModel)?.SaveName();
    }
}
