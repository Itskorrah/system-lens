using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SystemLens.App.ViewModels;

namespace SystemLens.App.Views;

public partial class ActivityPage : UserControl
{
    public ActivityPage()
    {
        InitializeComponent();
        Loaded += (_, _) => ShowSort();
    }

    private ActivityViewModel? Model => DataContext as ActivityViewModel;

    private void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true; // The view model sorts, because child rows must stay under their app.
        Model?.SortBy(Enum.Parse<ProcessSort>(e.Column.SortMemberPath));
        ShowSort();
    }

    private void ShowSort()
    {
        if (Model is { } model)
        {
            foreach (DataGridColumn column in Table.Columns)
            {
                column.SortDirection = column.SortMemberPath != model.Sort.ToString() ? null
                    : model.Descending ? ListSortDirection.Descending : ListSortDirection.Ascending;
            }
        }
    }

    private void OnEnter(object sender, MouseEventArgs e) => Hold(true);

    private void OnLeave(object sender, MouseEventArgs e) => Hold(false);

    private void Hold(bool hold)
    {
        if (Model is { } model)
        {
            model.HoldOrder = hold;
        }
    }

    /// <summary>The menu is about the row under the pointer.</summary>
    private void OnRightClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Table, (DependencyObject)e.OriginalSource) is DataGridRow { Item: ProcessRow row } && Model is { } model)
        {
            model.Selected = row;
        }
    }

    /// <summary>Quick clicks on the arrow beside a name open and close it, and nothing more.</summary>
    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var source = (DependencyObject)e.OriginalSource;
        if (e.ChangedButton == MouseButton.Left && ItemsControl.ContainerFromElement(Table, source) is DataGridRow { Item: ProcessRow } row && !IsInButton(source, row))
        {
            Model?.ShowDetails();
        }
    }

    private static bool IsInButton(DependencyObject? part, DependencyObject until)
    {
        for (; part is not null && part != until; part = part is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(part) : LogicalTreeHelper.GetParent(part))
        {
            if (part is System.Windows.Controls.Primitives.ButtonBase)
            {
                return true;
            }
        }

        return false;
    }

    private void OnMenu(object sender, ContextMenuEventArgs e) => e.Handled = Model?.HasSelection != true;

    private void OnMore(object sender, RoutedEventArgs e)
    {
        (Menu.PlacementTarget, Menu.Placement) = (MoreButton, System.Windows.Controls.Primitives.PlacementMode.Top);
        Menu.IsOpen = true;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && !e.IsRepeat && Model is { HasSelection: true } model)
        {
            _ = model.EndAsync();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.System && e.SystemKey == Key.Enter)
        {
            Model?.ShowDetails();
            e.Handled = true;
        }
        else if (e.Key == Key.F1 && Table.SelectedItem is ProcessRow { TopicId: { } topic })
        {
            ((App)Application.Current).ExplainCommand.Execute(topic);
            e.Handled = true;
        }
        else if (Table.SelectedItem is ProcessRow { CanExpand: true } row && ((e.Key == Key.Right && !row.IsExpanded) || (e.Key == Key.Left && row.IsExpanded) || e.Key is Key.Enter or Key.Space))
        {
            Model?.Toggle(row);
            e.Handled = true;
        }
    }
}
