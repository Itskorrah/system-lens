using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace SystemLens.App.Views;

public partial class MaintenancePage : UserControl
{
    public MaintenancePage()
    {
        InitializeComponent();
        Controls.TableKeys.HideWhenNarrow(DriverTable, 700, KindColumn, FromColumn);
    }

    /// <summary>Leaves half of a small window to the table. What needs more room above it scrolls.</summary>
    private void OnDriversResized(object sender, SizeChangedEventArgs e) => Needs.MaxHeight = Math.Max(80, e.NewSize.Height * 0.5);

    /// <summary>Copies the command. The user runs it, because SystemLens has no administrator rights and starts no commands.</summary>
    private void OnCopy(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        try
        {
            Clipboard.SetText((string)button.Tag);
            button.Content = "Copied";
        }
        catch (COMException)
        {
            button.Content = "Try again"; // Another app is using the clipboard.
        }
    }
}
