using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.Win32;
using SystemLens.App.Controls;
using SystemLens.App.ViewModels;
using SystemLens.Core.Formatting;
using SystemLens.Core.Machine;
using SystemLens.Core.Storage;

namespace SystemLens.App.Views;

public partial class StoragePage : UserControl
{
    public StoragePage()
    {
        InitializeComponent();
        TableKeys.HideWhenNarrow(LargestTable, 640, KindColumn);
        TableKeys.HideWhenNarrow(DeveloperTable, 760, DeveloperPath);
        SizeChanged += (_, _) => PlaceSelectionButtons();
        Loaded += (_, _) =>
        {
            Model.PropertyChanged += OnModelChanged;
            ShowChangeColumn();
        };
        Unloaded += (_, _) => Model.PropertyChanged -= OnModelChanged;
    }

    private StorageViewModel Model { get => field ??= (StorageViewModel)DataContext; }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StorageViewModel.MapVersion))
        {
            Map.Rebuild();
        }
        else if (e.PropertyName == nameof(StorageViewModel.ChangeNote))
        {
            ShowChangeColumn();
        }
        else if (e.PropertyName == nameof(StorageViewModel.Tab))
        {
            // The bar below starts empty on every tab, so no row may still look selected.
            FolderTable.UnselectAll();
            LargestTable.UnselectAll();
            DeveloperTable.UnselectAll();
        }
    }

    /// <summary>In a narrow window the buttons go below the path, which would otherwise be cut off.</summary>
    private void PlaceSelectionButtons()
    {
        bool narrow = ActualWidth < 820;
        DockPanel.SetDock(SelectionButtons, narrow ? Dock.Bottom : Dock.Right);
        SelectionButtons.Margin = narrow ? new Thickness(0, 8, 0, 0) : new Thickness(16, 0, 0, 0);
    }

    /// <summary>There is nothing to compare with until a second scan.</summary>
    private void ShowChangeColumn() => ChangeColumn.Visibility = Model.ChangeNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    private void OnChooseFolder(object sender, RoutedEventArgs e)
    {
        if (!Model.Shell.CanLeaveApp())
        {
            return;
        }

        var dialog = new OpenFolderDialog { Title = "Choose a folder to scan" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            Model.StartScanCommand.Execute(dialog.FolderName);
        }
    }

    private void OnItemDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: StorageItem item })
        {
            Model.Open(item);
        }
    }

    private void OnItemKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && FolderTable.SelectedItem is StorageItem { CanOpen: true } item)
        {
            Model.Open(item);
            FocusFirst();
            e.Handled = true;
        }
        else if (e.Key == Key.Back && Model.Current?.Parent is { } parent)
        {
            Model.Open(parent);
            FocusFirst();
            e.Handled = true;
        }
    }

    /// <summary>Keeps the keyboard in the table after its rows are replaced.</summary>
    private void FocusFirst()
    {
        if (FolderTable.Items.Count > 0)
        {
            FolderTable.CurrentCell = new DataGridCellInfo(FolderTable.Items[0], FolderTable.Columns[0]);
            FolderTable.SelectedIndex = 0;
            FolderTable.Focus();
        }
    }

    private void OnItemsSelected(object sender, SelectionChangedEventArgs e) =>
        Model.Selection = [.. FolderTable.SelectedItems.Cast<StorageItem>().Select(i => (i.FullPath, i.IsFolder, i.Bytes))];

    private void OnLargestSelected(object sender, SelectionChangedEventArgs e) =>
        Model.Selection = [.. LargestTable.SelectedItems.Cast<LargeFile>().Select(f => (f.FullPath, false, f.Bytes))];

    private void OnDeveloperSelected(object sender, SelectionChangedEventArgs e) =>
        Model.DeveloperSelection = [.. DeveloperTable.SelectedItems.Cast<DeveloperRow>()];

    private void OnCellSelected(object? sender, TreemapCellEventArgs e)
    {
        TreemapCell cell = e.Cell;
        if (cell.Rest)
        {
            return;
        }

        string path = cell.IsFile ? Path.Combine(cell.Directory.FullPath, cell.Directory.Files[cell.FileIndex].Name) : cell.Directory.FullPath;

        // Something directly in this folder is also a row in the table, so select it there too.
        if (Model.Items.FirstOrDefault(i => i.FullPath == path) is { } row)
        {
            FolderTable.SelectedItem = row;
            FolderTable.ScrollIntoView(row);
        }
        else
        {
            FolderTable.UnselectAll();
            Model.Selection = [(path, !cell.IsFile, cell.Bytes)];
        }
    }

    private void OnCellOpened(object? sender, TreemapCellEventArgs e) => Model.Open(e.Cell.Directory);
}

public sealed class IsBrowsing : IValueConverter
{
    public static IsBrowsing Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is StorageTab.Map or StorageTab.Largest or StorageTab.Developer ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class IsNot : IValueConverter
{
    public static IsNot Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class IsNotScanning : IValueConverter
{
    public static IsNotScanning Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is StoragePhase.Scanning ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class IsMissing : IValueConverter
{
    public static IsMissing Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class VolumeShare : IValueConverter
{
    public static VolumeShare Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is VolumeInfo { TotalBytes: > 0 } v ? (double)v.UsedBytes / v.TotalBytes : 0d;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class VolumeText : IValueConverter
{
    public static VolumeText Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is VolumeInfo v ? $"{Format.Bytes(v.FreeBytes)} free of {Format.Bytes(v.TotalBytes)}" : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
