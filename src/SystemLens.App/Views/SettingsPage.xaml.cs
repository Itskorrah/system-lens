using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SystemLens.App.ViewModels;

namespace SystemLens.App.Views;

public partial class SettingsPage : UserControl
{
    private SettingsViewModel? _page;

    public SettingsPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _page = DataContext as SettingsViewModel;
            if (_page is not null)
            {
                _page.PropertyChanged += OnChanged;
                Reveal();
            }
        };
        Unloaded += (_, _) =>
        {
            if (_page is not null)
            {
                _page.PropertyChanged -= OnChanged;
            }
        };
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs change)
    {
        if (change.PropertyName == nameof(SettingsViewModel.Wanted))
        {
            Reveal();
        }
    }

    /// <summary>Scrolls to the part that was asked for and puts the keyboard there, once the search has closed.</summary>
    private void Reveal()
    {
        if (_page?.Wanted is not { } part)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (_page?.Wanted != part)
            {
                return;
            }

            _page.Wanted = null;
            var title = (FrameworkElement)FindName(part + "Part");
            Scroll.ScrollToVerticalOffset(title.TranslatePoint(default, Parts).Y);
            UIElement? target = Parts.Children.Cast<UIElement>().Skip(Parts.Children.IndexOf(title) + 1).Select(FirstControl).FirstOrDefault(c => c is not null);
            target?.Focus();
        });
    }

    private static UIElement? FirstControl(UIElement element) => element switch
    {
        Control { IsVisible: true, IsEnabled: true, Focusable: true } => element,
        Panel { IsVisible: true } panel => panel.Children.Cast<UIElement>().Select(FirstControl).FirstOrDefault(c => c is not null),
        _ => null,
    };
}
