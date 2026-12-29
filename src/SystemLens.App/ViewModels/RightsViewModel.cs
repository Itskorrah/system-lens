using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Windows.Machine;

namespace SystemLens.App.ViewModels;

/// <summary>Offers administrator rights once, and later only where they would help. Windows always asks its own question.</summary>
public sealed partial class RightsViewModel(AppServices services, ShellViewModel shell) : ObservableObject
{
    public const string AskSetting = "rights.ask";
    private const string OfferedSetting = "rights.offered";

    public bool Has => services.Rights.Has;
    public bool CanGet => !Has && services.Rights.CanGet;

    public string Text => Has ? "SystemLens has administrator rights now. Everything you do in it has them until you close it. Apps and pages that it opens do not get them."
        : CanGet ? "SystemLens runs without administrator rights. With them you can also end tasks of Windows and of other users, start and stop services, switch startup apps of all users, change settings of the whole PC, Windows features and DNS servers, repair Windows, and see frame rates and what each app does on the network. Everything else works without them."
        : "This account has no administrator rights to give. If you enter the password of another account, SystemLens shows and changes what belongs to that account.";

    /// <summary>Off as delivered.</summary>
    public bool AsksAtStart
    {
        get => IsAskedAtStart(services);
        set
        {
            services.History.SetSetting(AskSetting, value ? "on" : "off");
            OnPropertyChanged();
        }
    }

    public static bool IsAskedAtStart(AppServices services) => services.History.GetSetting(AskSetting) == "on";

    /// <summary>The first time SystemLens is open, and never again.</summary>
    public void OfferOnce()
    {
        if (CanGet && services.History.GetSetting(OfferedSetting) is null)
        {
            services.History.SetSetting(OfferedSetting, "yes");
            Offer();
        }
    }

    [RelayCommand]
    public void Offer() => shell.Confirm = new ConfirmViewModel("Use administrator rights?",
        "With them you can also end tasks of Windows and of other users, start and stop services, switch startup apps of all users, change settings of the whole PC, Windows features and DNS servers, repair Windows, and see frame rates and what each app does on the network. Everything else works without them.\n\n"
        + "SystemLens starts again, and Windows asks you first. It shows an unknown publisher, because SystemLens is not signed. Everything you do in SystemLens then has these rights until you close it.",
        "Start again with them", "Ask Windows each time SystemLens starts", isAlways =>
        {
            if (isAlways)
            {
                AsksAtStart = true;
            }

            Get();
        }, () => shell.Confirm = null)
    { CancelLabel = "Not now" };

    [RelayCommand]
    public void Get()
    {
        if (!CanGet || !shell.MayCloseNow())
        {
            return;
        }

        if (services.IsDemo)
        {
            shell.Notice = "This is the demo, so it does not ask Windows for administrator rights.";
            return;
        }

        switch (services.Rights.StartAgain())
        {
            case RightsAnswer.Started:
                System.Windows.Application.Current.MainWindow?.Close();
                break;
            case RightsAnswer.Declined:
                shell.Notice = "SystemLens goes on without administrator rights.";
                break;
            default:
                shell.Notice = "Windows could not start SystemLens with administrator rights.";
                break;
        }
    }
}
