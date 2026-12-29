using System.Windows;

using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SystemLens.App.Controls;

/// <summary>
/// Keyboard rules for every table. Tab leaves the table, where WPF would walk through each cell and change the selection.
/// Up from the first row reaches the headings, where Space sorts. Space or Enter on a row presses its one button or box.
/// </summary>
internal static class TableKeys
{
    public static void Register()
    {
        EventManager.RegisterClassHandler(typeof(DataGrid), UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnKey));

        // By default Enter moves to the next row, which would quietly change what the buttons below act on.
        EventManager.RegisterClassHandler(typeof(DataGrid), UIElement.KeyDownEvent, new KeyEventHandler((_, e) => e.Handled |= e.Key == Key.Enter));
    }

    /// <summary>Hides less important columns when a table is too narrow to show them properly.</summary>
    public static void HideWhenNarrow(DataGrid table, double below, params DataGridColumn[] columns) => table.SizeChanged += (_, _) =>
        table.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            Visibility wanted = table.ActualWidth < below ? Visibility.Collapsed : Visibility.Visible;
            if (table.ActualWidth == 0 || columns.All(c => c.Visibility == wanted))
            {
                return;
            }

            // Hiding a column during layout, or without asking for the widths again, leaves the others at their minimum.
            DataGridLength[] widths = [.. table.Columns.Select(c => c.Width)];
            foreach (DataGridColumn column in columns)
            {
                column.Visibility = wanted;
            }

            for (int i = 0; i < widths.Length; i++)
            {
                table.Columns[i].Width = 0;
                table.Columns[i].Width = new DataGridLength(widths[i].Value, widths[i].UnitType);
            }
        });

    /// <summary>Selecting a row shows its explanation below, which makes the table shorter. The row must not slip out of sight then.</summary>
    public static void KeepSelectionInView(DataGrid table) => table.SizeChanged += (_, e) =>
    {
        if (e.HeightChanged)
        {
            table.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (table.SelectedItem is { } row && table.IsVisible)
                {
                    table.ScrollIntoView(row);
                }
            });
        }
    };

    internal static void OnKey(object sender, KeyEventArgs e)
    {
        var table = (DataGrid)sender;
        if (e.Key == Key.Tab && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift && e.OriginalSource is UIElement from)
        {
            // Cells sit in a Tab scope of their own row. Starting from the row skips it.
            UIElement start = Ancestor<DataGridRow>(from) ?? from;
            e.Handled = start.MoveFocus(new TraversalRequest(Keyboard.Modifiers == ModifierKeys.Shift ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
        }
        else if (Ancestor<DataGridColumnHeader>(e.OriginalSource) is { Column: { } column } header)
        {
            e.Handled = OnHeaderKey(table, header, column, e.Key);
        }
        else if (e.Key == Key.Up && table.CurrentCell.Column is { } current && table.Items.IndexOf(table.CurrentItem) == 0)
        {
            e.Handled = Headers(table).FirstOrDefault(h => h.Column == current)?.Focus() == true;
        }
        else if (e.Key is Key.Space or Key.Enter && e.OriginalSource is not ButtonBase && Ancestor<DataGridRow>(e.OriginalSource) is { } row)
        {
            ButtonBase[] controls = [.. Descendants<ButtonBase>(row).Where(b => b is { IsVisible: true, IsEnabled: true })];
            e.Handled = controls.Length == 1 && Press(controls[0]);
        }
    }

    private static bool OnHeaderKey(DataGrid table, DataGridColumnHeader header, DataGridColumn column, Key key)
    {
        switch (key)
        {
            case Key.Left or Key.Right:
                List<DataGridColumnHeader> all = [.. Headers(table)];
                int next = all.IndexOf(header) + (key == Key.Right ? 1 : -1);
                return next >= 0 && next < all.Count && all[next].Focus();
            case Key.Down when table.Items.Count > 0:
                table.CurrentCell = new DataGridCellInfo(table.Items[0], column);
                table.SelectedIndex = 0;
                table.ScrollIntoView(table.Items[0], column);
                (column.GetCellContent(table.Items[0])?.Parent as UIElement ?? table).Focus();
                return true;
            case Key.Space when Descendants<ToggleButton>(header).FirstOrDefault(b => b.IsEnabled) is { } box:
                return Press(box);
            default:
                // A heading is a button, so Space already sorts.
                return false;
        }
    }

    private static bool Press(ButtonBase control)
    {
        switch (control)
        {
            case ToggleButton box:
                box.SetCurrentValue(ToggleButton.IsCheckedProperty, box.IsChecked != true);
                box.GetBindingExpression(ToggleButton.IsCheckedProperty)?.UpdateSource();
                return true;

            case Button { Command: { } command } button when command.CanExecute(button.CommandParameter):
                command.Execute(button.CommandParameter);
                return true;
            default:
                return false;
        }
    }

    private static IEnumerable<DataGridColumnHeader> Headers(DataGrid table) =>
        Descendants<DataGridColumnHeader>(table).Where(h => h is { Column: not null, IsVisible: true }).OrderBy(h => h.Column.DisplayIndex);

    private static T? Ancestor<T>(object? source)
        where T : DependencyObject
    {
        for (var at = source as DependencyObject; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (at is T found)
            {
                return found;
            }
        }

        return null;
    }

    internal static IEnumerable<T> Descendants<T>(DependencyObject from)
        where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(from, i);
            if (child is T found)
            {
                yield return found;
            }

            foreach (T deeper in Descendants<T>(child))
            {
                yield return deeper;
            }
        }
    }
}
