using System.Windows.Controls;
using SystemLens.App.Controls;
using SystemLens.App.ViewModels;

namespace SystemLens.App.Views;

public partial class WindowsSettingsPage : UserControl
{
    public WindowsSettingsPage()
    {
        InitializeComponent();
        TableKeys.HideWhenNarrow(Table, 640, DefaultColumn);
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is WindowsSettingsViewModel page)
            {
                page.PropertyChanged += (_, change) =>
                {
                    if (change.PropertyName == nameof(WindowsSettingsViewModel.Current))
                    {
                        Detail.ScrollToTop();
                    }
                };
            }
        };
    }
}
