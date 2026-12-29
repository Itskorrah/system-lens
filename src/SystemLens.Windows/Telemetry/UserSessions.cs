using System.Runtime.InteropServices;
using SystemLens.Core.Telemetry;

namespace SystemLens.Windows.Telemetry;

/// <summary>Asks Windows who is signed in. Needs no administrator rights.</summary>
public sealed unsafe partial class UserSessions : IUserSessions
{
    private const int SessionInformation = 24;
    private const int Active = 0;

    public IReadOnlyList<UserSession>? Read()
    {
        SessionEntry* list;
        uint count;
        if (WTSEnumerateSessions(0, 0, 1, &list, &count) == 0)
        {
            return null;
        }

        var users = new List<UserSession>();
        try
        {
            for (uint i = 0; i < count; i++)
            {
                if (Read(list[i].Id) is { } user)
                {
                    users.Add(user);
                }
            }
        }
        finally
        {
            WTSFreeMemory(list);
        }

        return users;
    }

    /// <summary>Null for a session without a person, such as the one of the services.</summary>
    private static UserSession? Read(int session)
    {
        byte* data;
        uint size;
        if (WTSQuerySessionInformation(0, session, SessionInformation, &data, &size) == 0)
        {
            return null;
        }

        try
        {
            // WTSINFOW: the state, the number, six counters, the names of the station, the domain and the user, and five times.
            if (size < 216 || *(char*)(data + 130) == 0)
            {
                return null;
            }

            long signedIn = *(long*)(data + 200);
            return new UserSession(session, new string((char*)(data + 130)), *(int*)data == Active, signedIn > 0 ? DateTimeOffset.FromFileTime(signedIn) : null);
        }
        finally
        {
            WTSFreeMemory(data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SessionEntry
    {
        public int Id;
        public char* Station;
        public int State;
    }

    [LibraryImport("wtsapi32", EntryPoint = "WTSEnumerateSessionsW")]
    private static partial int WTSEnumerateSessions(nint server, uint reserved, uint version, SessionEntry** list, uint* count);

    [LibraryImport("wtsapi32", EntryPoint = "WTSQuerySessionInformationW")]
    private static partial int WTSQuerySessionInformation(nint server, int session, int kind, byte** data, uint* size);

    [LibraryImport("wtsapi32")]
    private static partial void WTSFreeMemory(void* memory);
}
