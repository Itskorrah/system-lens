using SystemLens.Core.Profiles;

namespace SystemLens.App.Services;

/// <summary>Which profile is on, for every page. Read again when the PC is read again, because settings also change elsewhere. Lives on the interface thread.</summary>
public sealed class ProfileState
{
    private readonly AppServices _services;
    private int _reading;

    public ProfileState(AppServices services, SystemState state)
    {
        _services = services;
        state.Changed += (_, _) => _ = RefreshAsync();
    }

    public event EventHandler? Changed;

    public ActiveProfile? Active { get; private set; }

    /// <summary>Why it is not known whether a profile is on, or null.</summary>
    public string? Problem { get; private set; }

    public async Task RefreshAsync()
    {
        int reading = ++_reading;
        ActiveProfile? active = null;
        string? problem = null;
        try
        {
            active = await Task.Run(_services.Profiles.Read);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            problem = "SystemLens could not read whether a profile is on. " + ex.Message;
        }

        if (reading == _reading)
        {
            (Active, Problem) = (problem is null ? active : Active, problem);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
