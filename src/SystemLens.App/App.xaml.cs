using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using SystemLens.App.Demo;
using SystemLens.App.Services;
using SystemLens.App.ViewModels;

namespace SystemLens.App;

public partial class App : Application
{
    private const string InstanceName = @"Local\SystemLens.Instance";
    private Mutex? _instance;
    private AppServices? _services;
    private ShellViewModel? _shell;
    private ThemeChoice _theme;

    public App() => ExplainCommand = new RelayCommand<string>(id => _shell?.Explain.Open(id!), id => id is not null);

    /// <summary>Tests turn this off. Startup opens the services of the real PC.</summary>
    internal bool OpensOnStartup { get; init; } = true;

    /// <summary>Used by every underlined term, wherever it is.</summary>
    public ICommand ExplainCommand { get; }

    public void ApplyTheme(ThemeChoice choice)
    {
        _theme = choice;
        bool dark = choice == ThemeChoice.Dark || (choice == ThemeChoice.System && WindowsUsesDark());
        Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri($"/SystemLens;component/Theme/{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative) };
        (MainWindow as MainWindow)?.ApplyCaption(dark);
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!OpensOnStartup)
        {
            return;
        }

        bool demo = e.Args.Contains("--demo");
        int capture = Array.IndexOf(e.Args, "--capture");
        string? captureFolder = capture >= 0 && capture + 1 < e.Args.Length ? e.Args[capture + 1] : null;
        if (!demo && captureFolder is null)
        {
            // Two copies would record history twice and could run two changes at once.
            _instance = new Mutex(true, InstanceName, out bool first);
            if (!first)
            {
                MessageBox.Show("SystemLens is already open.", "SystemLens", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }
        }

        try
        {
            _services = demo ? DemoMachine.Create(Dispatcher) : AppServices.CreateReal(Dispatcher);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            MessageBox.Show("SystemLens could not open its history file.\n\n" + ex.Message, "SystemLens", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        _shell = new ShellViewModel(_services);
        var window = new MainWindow { DataContext = _shell };
        MainWindow = window;
        ApplyTheme(_shell.Settings.Theme);
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        if (captureFolder is not null)
        {
            await Views.Capture.RunAsync(window, _shell, _services, captureFolder);
            Shutdown();
            return;
        }

        window.Show();
        _services.Monitor.Start();
        await _shell.State.RefreshAsync();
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

    private static bool WindowsUsesDark() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_theme == ThemeChoice.System && e.Category == UserPreferenceCategory.General)
        {
            Dispatcher.BeginInvoke(() => ApplyTheme(ThemeChoice.System));
        }
    }
}
