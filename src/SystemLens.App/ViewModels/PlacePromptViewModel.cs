using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.Core.Formatting;
using SystemLens.Core.Machine;

namespace SystemLens.App.ViewModels;

public sealed record DriveChoice(string Root, string Label);

/// <summary>Asks for a new name or a new folder. It changes nothing itself: accepting leads to the review.</summary>
/// <param name="accept">Opens the review, or returns why that is not possible.</param>
public sealed partial class PlacePromptViewModel(string title, string label, string text, Func<string, Task<string?>> accept, Action close) : ObservableObject
{
    public string Title { get; } = title;
    public string Label { get; } = label;
    public string Hint { get; init; } = "";
    public bool CanBrowse { get; init; }

    /// <summary>How much of the text to select at first, so that typing a new name keeps the ending.</summary>
    public int SelectedLength { get; init; } = text.Length;

    public IReadOnlyList<DriveChoice> Drives { get; init; } = [];

    [ObservableProperty]
    public partial string Text { get; set; } = text;

    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsChecking { get; private set; }

    public static DriveChoice Choice(VolumeInfo volume) => new(volume.Root, $"{volume.DisplayName}, {Format.Bytes(volume.FreeBytes)} free");

    partial void OnTextChanged(string value) => Problem = "";

    [RelayCommand]
    public void Choose(DriveChoice drive) => Text = drive.Root;

    [RelayCommand]
    public async Task AcceptAsync()
    {
        if (IsChecking)
        {
            return;
        }

        IsChecking = true;
        try
        {
            Problem = await accept(Text) ?? "";
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            Problem = ex.Message;
        }
        finally
        {
            IsChecking = false;
        }
    }

    [RelayCommand]
    public void Cancel() => close();
}
