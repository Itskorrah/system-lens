using System.Windows.Controls;
using System.Windows.Threading;
using SystemLens.App.Controls;
using SystemLens.App.ViewModels;

namespace SystemLens.App.Views;

public partial class WindowsSettingsPage : UserControl
{
    public WindowsSettingsPage()
    {
        InitializeComponent();
        TableKeys.HideWhenNarrow(Table, 640, DefaultColumn);
        SizeChanged += (_, e) => Table.MaxHeight = Math.Max(120, e.NewSize.Height * (e.NewSize.Height < 600 ? 0.3 : 0.42)); // The explanation below must stay readable.
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is WindowsSettingsViewModel page)
            {
                page.PropertyChanged += (_, change) =>
                {
                    if (change.PropertyName == nameof(WindowsSettingsViewModel.Current))
                    {
                        Detail.ScrollToTop();
                        Dispatcher.InvokeAsync(() =>
                        {
                            if (page.Current is { } row)
                            {
                                Table.ScrollIntoView(row); // Once the table has its new rows.
                            }
                        }, DispatcherPriority.Loaded);
                    }
                };
            }
        };
    }
}
