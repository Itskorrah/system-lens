using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using SystemLens.App.ViewModels;

namespace SystemLens.App.Views;

public partial class MachinePage : UserControl
{
    public MachinePage() => InitializeComponent();

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(((MachineViewModel)DataContext).AsText());
            CopyButton.Content = "Copied";
        }
        catch (COMException)
        {
            CopyButton.Content = "Another app is using the clipboard. Try again";
        }
    }
}
