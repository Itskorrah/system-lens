using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SystemLens.App.ViewModels;

namespace SystemLens.App.Views;

public partial class DetailsCard : UserControl
{
    public DetailsCard()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is not null)
            {
                CopyButton.Content = "Copy";
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => CloseButton.Focus());
            }
        };
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(((ProcessDetailsViewModel)DataContext).AsText());
            CopyButton.Content = "Copied";
        }
        catch (COMException)
        {
            CopyButton.Content = "Try again"; // Another program holds the clipboard.
        }
    }
}
