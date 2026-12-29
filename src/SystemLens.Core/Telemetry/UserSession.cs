namespace SystemLens.Core.Telemetry;

/// <summary>Somebody who is signed in to this PC. Several people can be, one of them in front of it.</summary>
/// <param name="Session">The number that Windows gives each sign-in. Processes carry it too.</param>
/// <param name="IsActive">False when their programs run on while somebody else uses the PC.</param>
public sealed record UserSession(int Session, string Name, bool IsActive, DateTimeOffset? SignedInAt);

public interface IUserSessions
{
    /// <summary>Null when Windows does not say.</summary>
    IReadOnlyList<UserSession>? Read();
}
