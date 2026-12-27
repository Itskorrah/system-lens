using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using SystemLens.App.ViewModels;

namespace SystemLens.App.Views;

public partial class PlacePrompt : UserControl
{
    public PlacePrompt()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is PlacePromptViewModel prompt)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    Entry.Focus();
                    Entry.Select(0, prompt.SelectedLength);
                });
            }
        };
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var prompt = (PlacePromptViewModel)DataContext;
        var dialog = new OpenFolderDialog { Title = "Choose the new folder", InitialDirectory = Directory.Exists(prompt.Text) ? prompt.Text : "" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            prompt.Text = dialog.FolderName;
        }

        Entry.Focus();
        Entry.CaretIndex = Entry.Text.Length;
    }
}
