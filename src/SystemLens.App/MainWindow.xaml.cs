using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SystemLens.App.ViewModels;

namespace SystemLens.App;

public partial class MainWindow : Window
{
    private const int UseImmersiveDarkMode = 20;
    private const int CaptionColor = 35;
    private readonly Dictionary<UIElement, IInputElement?> _cameFrom = [];
    private const uint ColorOfWindows = 0xFFFFFFFF;
    private (bool Dark, bool OfWindows) _caption;

    public MainWindow()
    {
        InitializeComponent();
        FitTo(SystemParameters.WorkArea.Size);
        SourceInitialized += (_, _) => ApplyCaption(_caption.Dark, _caption.OfWindows);
        StateChanged += (_, _) => UpdateInView();
        IsVisibleChanged += (_, _) => UpdateInView();
        Scaled.SizeChanged += (_, _) => PlaceExplain(); // Another text size changes this without changing the window.
        DataContextChanged += (_, e) =>
        {
            var shell = (ShellViewModel)e.NewValue;
            shell.PropertyChanged += OnShellChanged;
            shell.Search.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(SearchViewModel.IsOpen))
                {
                    TrackFocus(SearchLayer, shell.Search.IsOpen);
                }
            };
            shell.Explain.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(ExplainViewModel.IsOpen))
                {
                    TrackFocus(ExplainHost, shell.Explain.IsOpen);
                }
            };
        };
    }

    /// <summary>On a small or strongly enlarged screen the usual size would put the title bar out of reach.</summary>
    internal void FitTo(Size screen)
    {
        (MinWidth, MinHeight) = (Math.Min(MinWidth, screen.Width), Math.Min(MinHeight, screen.Height));
        (Width, Height) = (Math.Min(Width, screen.Width), Math.Min(Height, screen.Height));
    }

    /// <summary>With larger text the window needs more room for the same things, as far as the screen has it.</summary>
    internal void ApplyTextSize(double scale)
    {
        Size screen = SystemParameters.WorkArea.Size;
        (MinWidth, MinHeight) = (Math.Min(820 * scale, screen.Width), Math.Min(560 * scale, screen.Height));
    }

    /// <summary>Colours the native title bar to match, which keeps Windows' own snap layouts and window menu.</summary>
    /// <param name="ofWindows">Leaves the colour to Windows, as contrast themes need it.</param>
    public void ApplyCaption(bool dark, bool ofWindows)
    {
        _caption = (dark, ofWindows);
        nint handle = new WindowInteropHelper(this).Handle;
        if (handle == 0)
        {
            return;
        }

        int mode = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, UseImmersiveDarkMode, ref mode, sizeof(int));
        if (TryFindResource("Window") is SolidColorBrush { Color: var c })
        {
            int color = ofWindows ? unchecked((int)ColorOfWindows) : c.R | (c.G << 8) | (c.B << 16);
            _ = DwmSetWindowAttribute(handle, CaptionColor, ref color, sizeof(int)); // Windows 10 ignores this.
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (DataContext is not ShellViewModel shell)
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            // Escape closes the topmost layer. It never stops a change that is already running.
            if (shell.Search.IsOpen)
            {
                shell.Search.Close();
            }
            else if (shell.Dialog is { Phase: not PlanPhase.Running } dialog)
            {
                dialog.Cancel();
            }
            else if (shell.Prompt is { } prompt)
            {
                prompt.Cancel();
            }
            else if (shell.Confirm is { } confirm)
            {
                confirm.Cancel();
            }
            else if (shell.Details is { } details)
            {
                details.Close();
            }
            else if (shell.Tune is { } tune)
            {
                tune.Close();
            }
            else if (!shell.HasLayer && shell.Explain.IsOpen)
            {
                shell.Explain.Close();
            }
            else
            {
                return;
            }

            e.Handled = true;
        }
        else if (!shell.HasLayer && Keyboard.Modifiers == ModifierKeys.Control && e.Key is >= Key.D0 and <= Key.D9)
        {
            // 0 follows 9 on the keyboard, so it stands for the tenth page.
            int page = e.Key == Key.D0 ? 9 : e.Key - Key.D1;
            if (page < shell.Pages.Count)
            {
                shell.SelectedPage = shell.Pages[page];
                e.Handled = true;
            }
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (DataContext is ShellViewModel { Dialog.Phase: PlanPhase.Running } shell)
        {
            e.Cancel = true;
            shell.Notice = "A change is still running. Stop it or let it finish before closing.";
        }
        else
        {
            (DataContext as ShellViewModel)?.Gaming.FinishBeforeExit();
        }
    }

    /// <summary>In a narrow window the explanation covers part of the page instead of squeezing it.</summary>
    internal void PlaceExplain()
    {
        bool narrow = Scaled.ActualWidth < 1060;
        System.Windows.Controls.Grid.SetColumn(ExplainHost, narrow ? 1 : 2);
        ExplainHost.HorizontalAlignment = narrow ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
    }

    private void UpdateInView()
    {
        if (DataContext is ShellViewModel shell)
        {
            shell.SetInView(IsVisible && WindowState != WindowState.Minimized);
        }
    }

    /// <summary>The page behind an open layer must not take keyboard input.</summary>
    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.HasLayer))
        {
            bool open = ((ShellViewModel)sender!).HasLayer;
            if (open)
            {
                TrackFocus(DialogLayer, true);
            }

            Shell.IsEnabled = !open;
            if (!open)
            {
                TrackFocus(DialogLayer, false);
            }
        }
    }

    /// <summary>Moves the keyboard into a layer that opens, and back to where it was when the layer closes.</summary>
    private void TrackFocus(UIElement layer, bool open)
    {
        if (open)
        {
            _cameFrom.TryAdd(layer, Keyboard.FocusedElement);
            if (layer == ExplainHost)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => layer.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)));
            }

            return;
        }

        _cameFrom.Remove(layer, out IInputElement? from);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            // What had the focus may be gone, for example a row that was moved to the Recycle Bin.
            if (from is not UIElement { IsVisible: true, IsEnabled: true } element || !element.Focus())
            {
                PageHost.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }
        });
    }

    [LibraryImport("dwmapi")]
    private static partial int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
