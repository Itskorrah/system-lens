using System.Runtime.InteropServices;
using System.Security.Principal;

namespace SystemLens.Windows.Machine;

/// <summary>SystemLens runs with one account while somebody else is signed in to Windows.</summary>
public sealed record OtherAccount(string RunsAs, string SignedIn);

/// <summary>
/// Finds out whose settings SystemLens would change. Someone without administrator rights who starts it as administrator
/// types the password of another account, and from then on everything that belongs to an account belongs to that one.
/// </summary>
public static partial class AccountReader
{
    private const int CurrentSession = -1;
    private const int UserName = 5;
    private const int DomainName = 7;

    /// <summary>Null when both are the same person, and also when Windows does not say who is signed in.</summary>
    public static OtherAccount? Read() => Compare(Ask(DomainName), Ask(UserName));

    internal static OtherAccount? Compare(string domain, string user)
    {
        using WindowsIdentity current = WindowsIdentity.GetCurrent();
        string signedIn = domain + "\\" + user;
        if (user.Length == 0 || string.Equals(current.Name, signedIn, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            // One account can have several spellings, so its number decides.
            if (new NTAccount(domain, user).Translate(typeof(SecurityIdentifier)).Equals(current.User))
            {
                return null;
            }
        }
        catch (SystemException)
        {
            return null; // Windows cannot say who this is, for example without its network. A guess could frighten for nothing.
        }

        string runsAs = current.Name[(current.Name.LastIndexOf('\\') + 1)..];
        return string.Equals(runsAs, user, StringComparison.OrdinalIgnoreCase) ? new(current.Name, signedIn) : new(runsAs, user);
    }

    private static string Ask(int what)
    {
        if (!WTSQuerySessionInformationW(0, CurrentSession, what, out nint text, out _))
        {
            return "";
        }

        try
        {
            return Marshal.PtrToStringUni(text) ?? "";
        }
        finally
        {
            WTSFreeMemory(text);
        }
    }

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSQuerySessionInformationW(nint server, int session, int what, out nint text, out int bytes);

    [LibraryImport("wtsapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void WTSFreeMemory(nint memory);
}
