using CommunityToolkit.Mvvm.ComponentModel;
using SystemLens.App.Services;

namespace SystemLens.App.ViewModels;

/// <summary>One tab of the Developer page. App.xaml maps each kind of section to its view.</summary>
public abstract class StudioSection(string id, string title) : ObservableObject
{
    /// <summary>Lower case, without spaces. Used for picture names and to open a section from elsewhere.</summary>
    public string Id { get; } = id;
    public string Title { get; } = title;

    /// <summary>Everyday words that lead to this section in the search.</summary>
    public virtual string SearchWords => "";

    /// <summary>Called each time the section comes into view. Read only what is missing, and not on this thread.</summary>
    public virtual void Show()
    {
    }

    /// <summary>Called when it is no longer in view. Live updates stop here.</summary>
    public virtual void Hide()
    {
    }

    /// <inheritdoc cref="PageViewModel.WalkAsync" />
    internal virtual Task WalkAsync(Func<string, Task> look) => look("");

    /// <summary>What a screen reader calls the tab.</summary>
    public override string ToString() => Title;
}

/// <summary>What a developer has on this PC and how it belongs together.</summary>
public sealed partial class DeveloperViewModel : PageViewModel
{
    public DeveloperViewModel(AppServices services, SystemState state, ShellViewModel shell)
        : base("developer", "Developer", "\uE943")
    {
        Sections =
        [
            new StudioOverviewSection(services, state, shell, this),
        ];
        Section = Sections[0];
    }

    public IReadOnlyList<StudioSection> Sections { get; }

    [ObservableProperty]
    public partial StudioSection Section { get; set; }

    public override string SearchWords => "developer programming coding code git sdk runtime studio devops";
    public override IEnumerable<PagePlace> Places => Sections.Select(s => new PagePlace(s.Title, s.SearchWords, () => Section = s));

    /// <summary>Opens the section with this id.</summary>
    public void Open(string id) => Section = Sections.Single(s => s.Id == id);

    internal override async Task WalkAsync(Func<string, Task> look)
    {
        foreach (StudioSection section in Sections)
        {
            Section = section;
            await section.WalkAsync(state => look(state.Length == 0 ? section.Id : section.Id + "-" + state));
        }

        Section = Sections[0];
    }

    protected override void OnShown() => Section.Show();

    protected override void OnHidden() => Section.Hide();

    partial void OnSectionChanged(StudioSection oldValue, StudioSection newValue)
    {
        if (IsShown)
        {
            oldValue?.Hide();
            newValue.Show();
        }
    }
}

/// <summary>The first tab: what exists and what uses it.</summary>
public sealed class StudioOverviewSection(AppServices services, SystemState state, ShellViewModel shell, DeveloperViewModel studio) : StudioSection("overview", "Overview")
{
    internal AppServices Services { get; } = services;
    internal SystemState State { get; } = state;
    internal ShellViewModel Shell { get; } = shell;
    internal DeveloperViewModel Studio { get; } = studio;
}
