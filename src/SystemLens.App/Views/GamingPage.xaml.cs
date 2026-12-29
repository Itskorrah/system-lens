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
        TableKeys.HideWhenNarrow(GameTable, 780, CountColumn, LastColumn);
        TableKeys.HideWhenNarrow(GameTable, 620, SourceColumn);
        TableKeys.KeepSelectionInView(GameTable);
        Asked.SizeChanged += (_, _) => ShareHeight();
        Head.SizeChanged += (_, _) => ShareHeight();
        SizeChanged += (_, e) =>
        {
            ShareHeight();
            AutoBox.Content = e.NewSize.Width < 760 ? "Record automatically" : "Record my games automatically";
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
        double titleAndTabs = 112 + Purpose.ActualHeight + Asked.ActualHeight;
        double left = ActualHeight - titleAndTabs - Head.ActualHeight - Table.Margin.Top - Table.MinHeight;
        bool isCrowded = left < 120 && (DataContext as GamingViewModel)?.IsIntroOpen == true; // The steps go first until they are closed.
        AccessScroll.MaxHeight = Math.Max(100, ActualHeight - 430 - Asked.ActualHeight);
        GameDetail.Visibility = AccessHelp.IsExpanded && ActualHeight < 700 ? Visibility.Collapsed : Visibility.Visible; // Otherwise no room is left for the games.
        DetailPart.MaxHeight = isCrowded ? 0 : Math.Max(120, Math.Min(left, ActualHeight * (ActualHeight < 600 ? 0.42 : 0.56)));
    }

    /// <summary>Goes to what else happened at the stutters of the session.</summary>
    internal void ShowMeanwhile()
    {
        ShowGroup(MetricGroup.Stutters);
        FrameworkElement part = TableKeys.Descendants<StackPanel>(this).First(p => p.Name == "MeanwhilePart" && p.IsVisible);
        DetailScroll.ScrollToVerticalOffset(part.TranslatePoint(default, (UIElement)DetailScroll.Content).Y);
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

    private void OnNotesLeft(object sender, KeyboardFocusChangedEventArgs e) => (DataContext as GamingViewModel)?.SaveNotes();

    /// <summary>For screenshots: opens or closes the comparison with earlier sessions and scrolls to it.</summary>
    internal void ShowUsual(bool open)
    {
        UsualPart.IsExpanded = NotesPart.IsExpanded = open;
        UpdateLayout();
        DetailScroll.ScrollToVerticalOffset(open ? UsualPart.TranslatePoint(default, (UIElement)DetailScroll.Content).Y : 0);
    }

    private void OnAccessToggled(object sender, RoutedEventArgs e) => ShareHeight();

    internal void ShowAccess() => AccessHelp.IsExpanded = !AccessHelp.IsExpanded;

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
