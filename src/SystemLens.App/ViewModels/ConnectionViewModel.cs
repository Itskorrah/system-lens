using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Connection;
using SystemLens.Core.Diagnostics;

namespace SystemLens.App.ViewModels;

/// <summary>One stop of the way as it is drawn. "Testing" exists only while the test is there, and "Beyond" lies behind the place where it stops.</summary>
public sealed record StationView(string Name, string State, string Detail, bool IsLast)
{
    public static IReadOnlyList<StationView> Of(IReadOnlyList<Station> stations)
    {
        int stop = stations.TakeWhile(s => s.State != StationState.Stops).Count();
        return [.. stations.Select((s, i) => new StationView(s.Name, i > stop && s.State == StationState.Stops ? "Beyond" : s.State.ToString(), s.State == StationState.NotTested ? "" : s.Detail, i == stations.Count - 1))];
    }

    public string Word => State switch
    {
        "Works" => "Works",
        "Slow" => "Slow",
        "Stops" => "Stops here",
        "Beyond" => "Not reached",
        "Testing" => "Testing",
        "Unclear" => "Not clear",
        _ => "Not tested",
    };

    public string FullName => $"{Name}: {Word}. {Detail}".TrimEnd();
}

public enum ConnectionTab { Test, NameServers }

/// <summary>Reads the connection when the page is opened. Anything that sends something waits for the button.</summary>
public sealed partial class ConnectionViewModel : PageViewModel
{
    private readonly AppServices _services;
    private readonly ShellViewModel _shell;
    private ConnectionFacts? _facts;
    private ConnectionTest? _test;
    private CancellationTokenSource? _stop;
    private int _reading;

    public ConnectionViewModel(AppServices services, ShellViewModel shell)
        : base("connection", "Connection", "\uE774")
    {
        _services = services;
        _shell = shell;
        Names = new NameServersViewModel(services, shell);
    }

    public NameServersViewModel Names { get; }

    [ObservableProperty]
    public partial ConnectionTab Tab { get; set; }

    partial void OnTabChanged(ConnectionTab value)
    {
        if (value == ConnectionTab.NameServers)
        {
            _ = Names.ReadAsync();
        }
    }

    [ObservableProperty]
    public partial string Heading { get; private set; } = "Reading the connection";

    [ObservableProperty]
    public partial string? Meaning { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<StationView> Stations { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<DetailPart> Detail { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<FindingAction> Actions { get; private set; } = [];

    /// <summary>What the button would contact. It belongs to the connection as it was read last.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<Contact> Contacts { get; private set; } = [];

    [ObservableProperty]
    public partial string? Note { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(TestLabel))]
    [NotifyCanExecuteChangedFor(nameof(TestCommand))]
    public partial bool IsTesting { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CannotTest))]
    [NotifyCanExecuteChangedFor(nameof(TestCommand))]
    public partial bool CanTest { get; private set; }

    public bool IsIdle => !IsTesting;
    public bool CannotTest => _facts is not null && !CanTest;
    public string TestLabel => _test is null ? "Test the connection" : "Test again";

    [RelayCommand]
    public void Go(FindingAction action)
    {
        if (action.Destination != ConnectionReport.SignIn)
        {
            _shell.Navigate(action.Destination);
        }
        else if (_shell.CanLeaveApp())
        {
            _shell.Notice = WindowsLinks.OpenSignIn() ? null : "Windows could not open a browser.";
        }
    }

    /// <summary>Reads the connection again without sending anything.</summary>
    [RelayCommand]
    public async Task ReloadAsync()
    {
        if (IsTesting)
        {
            return;
        }

        int turn = ++_reading;
        ConnectionFacts facts = await ReadAsync();
        if (turn != _reading || IsTesting)
        {
            return; // A newer look or a test has started in the meantime.
        }

        Note = null;
        if (_test is not null && !IsSameWay(facts))
        {
            _test = null;
            Note = "The connection changed after the last test, so its result was removed.";
        }

        Take(facts);
        ShowReport();
    }

    private bool CanStart => CanTest && IsIdle;

    [RelayCommand(CanExecute = nameof(CanStart))]
    public async Task TestAsync()
    {
        if (!CanStart)
        {
            return;
        }

        IsTesting = true;
        Note = null;
        using var stop = new CancellationTokenSource();
        _stop = stop;
        ConnectionTest? before = _test;
        try
        {
            // The user agreed to the list on the screen. If the PC is connected in another way by now, the list comes first.
            ConnectionFacts facts = await ReadAsync();
            stop.Token.ThrowIfCancellationRequested();
            bool isSame = IsSameWay(facts);
            Take(facts);
            if (!isSame)
            {
                _test = null;
                Note = "The connection changed in the meantime, so nothing was sent yet. Look at the new list and start again.";
                return;
            }

            Detail = [];
            Actions = [];
            var progress = new Progress<ConnectionTest>(t =>
            {
                if (_stop == stop && t.Step != TestStep.Done)
                {
                    ShowProgress(t);
                }
            });
            TimeSpan pause = TimeSpan.FromMilliseconds(_services.IsDemo ? 10 : 100);
            _test = await Task.Run(() => ConnectionCheck.RunAsync(_services.Connection, facts, progress, stop.Token, pause), stop.Token);
        }
        catch (OperationCanceledException)
        {
            _test = before;
            Note = "The test was stopped.";
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            _test = before;
            Note = "The test could not be finished. " + ex.Message;
        }
        finally
        {
            _stop = null;
            IsTesting = false;
            OnPropertyChanged(nameof(TestLabel));
            ShowReport();
        }
    }

    [RelayCommand]
    public void Stop() => _stop?.Cancel();

    protected override void OnShown()
    {
        _ = ReloadAsync();
        OnTabChanged(Tab);
    }

    /// <summary>Nothing goes on out of sight.</summary>
    protected override void OnHidden() => Stop();

    private async Task<ConnectionFacts> ReadAsync()
    {
        try
        {
            return await Task.Run(_services.Connection.Read);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            return new ConnectionFacts { Links = null };
        }
    }

    private void Take(ConnectionFacts facts)
    {
        _facts = facts;
        CanTest = ConnectionCheck.CanTest(facts);
        Contacts = CanTest ? ConnectionCheck.Contacts(facts) : [];
        OnPropertyChanged(nameof(CannotTest));
    }

    private bool IsSameWay(ConnectionFacts facts) =>
        _facts?.Way?.Id == facts.Way?.Id && ConnectionCheck.CanTest(facts) == CanTest && ConnectionCheck.Contacts(facts).SequenceEqual(Contacts);

    private void ShowProgress(ConnectionTest test)
    {
        Heading = test.Step switch
        {
            TestStep.Router => "Asking your router",
            TestStep.Names => "Looking up names",
            TestStep.Internet => "Opening the test page",
            _ => "Trying one address on the internet",
        };
        Meaning = "This takes less than half a minute, or longer if something does not answer.";
        int now = test.Step switch { TestStep.Router => 1, TestStep.Names => 2, _ => 3 };
        double[] names = [.. test.Lookups.Where(l => l.Outcome == LookupOutcome.Answered).Select(l => l.Milliseconds).Order()];
        (string Name, bool Works, string Detail)[] all =
        [
            ("This PC", true, _facts?.Way?.Name ?? "Connected"),
            ("Router", test.Router.Answered > 0 || test.RouterIsThere == true, test.Router.Median is { } ms ? ConnectionReport.Milliseconds(ms) : "No answer to pings"),
            ("Name lookup", names.Length > 0, names.Length > 0 ? ConnectionReport.Milliseconds(names[names.Length / 2]) : "No answer"),
            ("Internet", false, ""),
        ];
        Stations = [.. all.Select((s, i) => new StationView(s.Name, i == now ? "Testing" : i > now ? "NotTested" : s.Works ? "Works" : "Unclear", i < now ? s.Detail : "", i == all.Length - 1))];
    }

    private void ShowReport()
    {
        if (_facts is not { } facts)
        {
            return;
        }

        var report = ConnectionReport.Of(facts, _test);
        Heading = report.Title;
        Meaning = report.Meaning;
        Stations = StationView.Of(report.Stations);
        Actions = report.Actions;
        var parts = new List<DetailPart>();
        void Add(string label, IEnumerable<string> lines)
        {
            DetailItem[] items = [.. lines.Where(l => l.Length > 0).Select(l => new DetailItem(l))];
            if (items.Length > 0)
            {
                parts.Add(new DetailPart(label, items));
            }
        }

        Add("What was seen", report.Evidence);
        Add("How sure", [report.Sure]);
        Add("Limits", [report.Limits]);
        Add(report.IsProblem ? "What to try" : "How to check", report.Checks);
        Add("Good to know", report.AlsoSeen);
        parts.Add(new DetailPart("Adapters", facts.Links is not { } links ? [new DetailItem("Windows did not let them be read.")]
            : links.Count == 0 ? [new DetailItem("None found.")]
            : [.. links.OrderByDescending(l => l == facts.Way).ThenByDescending(l => l.IsUp).Select(l => new DetailItem(Describe(l, facts), l.Adapter))]));
        Detail = parts;
    }

    private static string Describe(NetworkLink link, ConnectionFacts facts)
    {
        string state = !link.IsUp ? "not connected" : link == facts.Way ? "in use" : link == facts.Near ? "carries the VPN" : "connected";
        string speed = link is { BitsPerSecond: { } bits, Kind: not (LinkKind.Vpn or LinkKind.Virtual) } ? ", " + ConnectionReport.Speed(bits) : "";
        string signal = link is { IsUp: true, SignalBars: { } bars } ? $", signal {bars} of 5" : "";
        return $"{link.Name}: {state}{speed}{signal}";
    }
}
