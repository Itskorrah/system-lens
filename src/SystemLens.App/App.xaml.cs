using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using SystemLens.App.Demo;
using SystemLens.App.Services;
using SystemLens.App.Theme;
using SystemLens.App.ViewModels;
using SystemLens.Windows.Machine;

namespace SystemLens.App;

public partial class App : Application
{
    private const string InstanceName = @"Local\SystemLens.Instance";
    private static readonly TimeSpan FreshOnReturn = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan FreshWhileOpen = TimeSpan.FromMinutes(10);
    private int _failures;
    private Mutex? _instance;
    private EventWaitHandle? _shown;
    private AppServices? _services;
    private ShellViewModel? _shell;
    private ThemeChoice _theme;
    private CustomLook _look = CustomLook.Dark;
    private string? _captureFolder;

    static App()
    {
        Controls.TableKeys.Register();
        Controls.KeyboardScrolling.Register();
    }

    public App() => ExplainCommand = new RelayCommand<string>(id => _shell?.Explain.Open(id!), id => id is not null);

    /// <summary>Tests turn this off. Startup opens the services of the real PC.</summary>
    internal bool OpensOnStartup { get; init; } = true;

    /// <summary>Used by every underlined term, wherever it is.</summary>
    public ICommand ExplainCommand { get; }

    /// <summary>A contrast theme of Windows comes before the choice, because the user needs it to read anything at all.</summary>
    public void ShowTheme(ThemeChoice choice, CustomLook look) => ApplyTheme(choice, ContrastColors.OfWindows(), look);

    internal bool IsDark { get; private set; }

    /// <param name="look">Used only when the choice is Custom.</param>
    internal void ApplyTheme(ThemeChoice choice, ContrastColors? contrast, CustomLook? look = null)
    {
        (_theme, _look) = (choice, look ?? _look);
        CustomLook? own = choice == ThemeChoice.Custom ? _look.Shown : null;
        bool dark = contrast?.IsDark ?? own?.IsDark ?? (choice == ThemeChoice.Dark || (choice == ThemeChoice.System && WindowsUsesDark()));
        var theme = new ResourceDictionary { Source = new Uri($"/SystemLens;component/Theme/{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative) };
        if (contrast is not null)
        {
            contrast.PutInto(theme);
        }
        else
        {
            own?.PutInto(theme);
        }

        double scale = (own?.TextSize ?? 100) / 100.0; // Also with a contrast theme, because that sets no size.
        var transform = new ScaleTransform(scale, scale);
        transform.Freeze();
        theme["TextScale"] = transform;
        IsDark = dark;
        Resources.MergedDictionaries[0] = theme;
        (MainWindow as MainWindow)?.ApplyTextSize(scale);
        (MainWindow as MainWindow)?.ApplyCaption(dark, ofWindows: contrast is not null);
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!OpensOnStartup)
        {
            return;
        }

        DispatcherUnhandledException += OnUnexpected;
        bool demo = e.Args.Contains("--demo");
        int capture = Array.IndexOf(e.Args, "--capture");
        string? captureFolder = capture >= 0 && capture + 1 < e.Args.Length ? e.Args[capture + 1] : null;
        _captureFolder = captureFolder;
        if (!demo && captureFolder is null)
        {
            AdminRights.WaitForEarlier(e.Args);

            // Two copies would record history twice and could run two changes at once.
            if (!TryClaimInstance())
            {
                if (Presence.ShowWindow())
                {
                    Shutdown();
                    return;
                }

                MessageBox.Show("SystemLens is already open.", "SystemLens", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }
        }

        try
        {
            _services = demo ? DemoMachine.Create(Dispatcher) : AppServices.CreateReal(Dispatcher, MayStartAnew);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            MessageBox.Show("SystemLens could not open its history file.\n\n" + ex.Message, "SystemLens", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        if (!demo && captureFolder is null && RightsViewModel.IsAskedAtStart(_services) && _services.Rights is { Has: false, CanGet: true } && _services.Rights.StartAgain() == RightsAnswer.Started)
        {
            Shutdown(); // The copy with the rights takes over. When the question was declined, this one goes on without them.
            return;
        }

        _shell = new ShellViewModel(_services);
        var window = new MainWindow { DataContext = _shell };
        MainWindow = window;
        ShowTheme(_shell.Settings.Theme, _shell.Settings.Look.Current);
        if (captureFolder is null)
        {
            SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        }
        else
        {
            try
            {
                await Views.Capture.RunAsync(window, _shell, _services, captureFolder, e.Args.ElementAtOrDefault(capture + 2) is { } only && !only.StartsWith('-') ? only : null);
                Shutdown();
            }
            catch (Exception ex)
            {
                // Nobody looks at this window, so a notice in it would leave the app open for good.
                System.IO.File.WriteAllText(System.IO.Path.Combine(captureFolder, "failed.txt"), ex.ToString());
                Shutdown(1);
            }

            return;
        }

        window.Show();
        if (!demo && (_shown = Presence.Claim(Presence.Window)) is not null)
        {
            ThreadPool.RegisterWaitForSingleObject(_shown, (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (window.WindowState == WindowState.Minimized)
                {
                    window.WindowState = WindowState.Normal;
                }

                window.Activate();
            }), null, Timeout.Infinite, executeOnlyOnce: false);
        }

        if (!demo)
        {
            _shell.Rights.OfferOnce();
        }

        _services.Monitor.Start();
        SystemState state = _shell.State;
        window.Activated += (_, _) => _ = state.RefreshIfOlderAsync(FreshOnReturn);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        timer.Tick += (_, _) => _ = _services.Monitor.InView ? state.RefreshIfOlderAsync(FreshWhileOpen) : Task.CompletedTask;
        timer.Start();
        _ = _shell.ProfileOn.RefreshAsync(); // First, because reading the rest takes a while.
        await state.RefreshAsync();
    }

    /// <summary>Says what went wrong and keeps going, because a change or its undo may be on screen. Repeated failures end the app.</summary>
    private void OnUnexpected(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        if (_captureFolder is { } folder)
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "failed.txt"), e.Exception.ToString());
            Environment.Exit(1); // The pictures would show the notice instead of the screen.
        }

        if (_shell is null || ++_failures > 5)
        {
            MessageBox.Show("SystemLens has to close because of an error it did not expect.\n\n" + e.Exception.Message, "SystemLens", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        _shell.Notice = "Something went wrong that SystemLens did not expect: " + e.Exception.Message + " If this page looks wrong, open it again.";
        e.Handled = true;
    }

    /// <summary>Signing out or shutting down waits until a running change has come to a safe end. Windows shows that it is waiting for SystemLens.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        if (_shell?.StopRunningChange() == true)
        {
            e.Cancel = true;
        }

        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        _services?.Dispose();
        if (_services is { IsDemo: true })
        {
            try
            {
                System.IO.Directory.Delete(_services.DataFolder, recursive: true);
            }
            catch (System.IO.IOException)
            {
                // A leftover demo folder in Temp is harmless.
            }
        }

        _instance?.Dispose();
        base.OnExit(e);
    }

    private bool TryClaimInstance()
    {
        try
        {
            _instance = new Mutex(true, InstanceName, out bool first);
            return first;
        }
        catch (UnauthorizedAccessException)
        {
            return false; // A copy with administrator rights is open. It does not share the mutex with this one.
        }
    }

    private static bool MayStartAnew(string keptAs) => MessageBox.Show(
        "The history file is damaged and cannot be read. SystemLens can start with a new one.\n\n"
        + "Your PC stays as it is, but the list of earlier changes starts empty, so SystemLens cannot undo those changes. "
        + $"The damaged file is kept beside the new one as \"{keptAs}\".\n\nStart with a new history?",
        "SystemLens", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private static bool WindowsUsesDark() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility)
        {
            // Later, so that the colours have arrived in WPF as well.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, () => ShowTheme(_theme, _look));
        }
    }
}
