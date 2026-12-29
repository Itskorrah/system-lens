using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SystemLens.App.Controls;
using SystemLens.App.ViewModels;
using SystemLens.Core.Gaming;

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
        double titleAndTabs = 112 + Purpose.ActualHeight;
        double left = ActualHeight - titleAndTabs - Head.ActualHeight - Table.Margin.Top - Table.MinHeight;
        bool isCrowded = left < 120 && (DataContext as GamingViewModel)?.IsIntroOpen == true; // The steps go first until they are closed.
        DetailPart.MaxHeight = isCrowded ? 0 : Math.Max(120, Math.Min(left, ActualHeight * (ActualHeight < 600 ? 0.42 : 0.56)));
    }

    /// <summary>Opens one group and closes the others.</summary>
    internal void ShowGroup(MetricGroup kind)
    {
        if (DataContext is GamingViewModel page)
        {
            foreach (SessionGroup group in page.Groups)
            {
                group.IsOpen = group.Kind == kind;
            }

            UpdateLayout();
            if (GroupList.ItemContainerGenerator.ContainerFromIndex((int)kind) is FrameworkElement line)
            {
                DetailScroll.ScrollToVerticalOffset(line.TranslatePoint(default, (UIElement)DetailScroll.Content).Y);
            }
        }
    }

    private void OnMoreStutters(object sender, RoutedEventArgs e) => ((SessionGroup)((FrameworkElement)sender).DataContext).ShowAllStutters();

    private void OnTargetLeft(object sender, KeyboardFocusChangedEventArgs e) => (DataContext as GamingViewModel)?.SaveTarget();

    private void OnTargetKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            (DataContext as GamingViewModel)?.SaveTarget();
            e.Handled = true;
        }
    }

    private void SaveName()
    {
        NameBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        (DataContext as GamingViewModel)?.SaveName();
    }
}
