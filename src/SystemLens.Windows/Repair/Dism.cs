using System.ComponentModel;
using System.Runtime.InteropServices;
using SystemLens.Core.Features;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Repair;

internal enum ImageHealth { Healthy, Repairable, BeyondRepair }

/// <summary>One conversation with the servicing part of Windows. It needs administrator rights, and Windows allows only one at a time in a program.</summary>
internal sealed unsafe class Dism : IDisposable
{
    private static readonly Lock OneAtATime = new();
    private readonly uint _session;

    public Dism()
    {
        OneAtATime.Enter();
        bool isReady = false;
        try
        {
            Check(DismNative.Initialize(0, null, null)); // It writes to its usual log, which Windows looks after.
            isReady = true;
            Check(DismNative.Open(DismNative.ThisWindows, null, null, out _session));
        }
        catch
        {
            if (isReady)
            {
                _ = DismNative.Shutdown();
            }

            OneAtATime.Exit();
            throw;
        }
    }

    public void Dispose()
    {
        _ = DismNative.Close(_session);
        _ = DismNative.Shutdown();
        OneAtATime.Exit();
    }

    public PartState Read(string feature)
    {
        int result = DismNative.FeatureInfo(_session, feature, null, 0, out DismNative.Feature* info);
        if (result == DismNative.UnknownFeature)
        {
            return PartState.Missing;
        }

        Check(result);
        try
        {
            return info->State switch
            {
                0 or 2 or 3 => PartState.Off, // Not there, waiting to be turned on, or without its files.
                1 => PartState.OffAfterRestart,
                4 => PartState.On,
                5 => PartState.OnAfterRestart,
                _ => PartState.Unknown,
            };
        }
        finally
        {
            _ = DismNative.Free(info);
        }
    }

    public bool Switch(string feature, bool on, IProgress<int> percent) => With(percent, (progress, user) =>
        on ? DismNative.Enable(_session, feature, null, 0, 0, 0, 0, 0, 0, progress, user) : DismNative.Disable(_session, feature, null, 0, 0, progress, user));

    /// <param name="scan">Compares all files, which takes minutes. Otherwise only what earlier checks wrote down.</param>
    public ImageHealth Health(bool scan, IProgress<int> percent, CancellationToken cancellation)
    {
        int health = 0;
        _ = With(percent, (progress, user) => DismNative.Check(_session, scan ? 1 : 0, cancellation.WaitHandle.SafeWaitHandle.DangerousGetHandle(), progress, user, out health), cancellation);
        return (ImageHealth)health;
    }

    public bool Repair(IProgress<int> percent, CancellationToken cancellation) =>
        With(percent, (progress, user) => DismNative.Restore(_session, 0, 0, 0, cancellation.WaitHandle.SafeWaitHandle.DangerousGetHandle(), progress, user), cancellation);

    private delegate int Call(delegate* unmanaged<uint, uint, nint, void> progress, nint user);

    private static bool With(IProgress<int> percent, Call call, CancellationToken cancellation = default)
    {
        var handle = GCHandle.Alloc(percent);
        try
        {
            return Check(call(&OnProgress, GCHandle.ToIntPtr(handle)), cancellation) == DismNative.RestartNeeded;
        }
        finally
        {
            handle.Free();
        }
    }

    [UnmanagedCallersOnly]
    private static void OnProgress(uint now, uint total, nint user)
    {
        if (total > 0 && GCHandle.FromIntPtr(user).Target is IProgress<int> percent)
        {
            percent.Report((int)Math.Min(100, now * 100UL / total));
        }
    }

    private static int Check(int result, CancellationToken cancellation = default)
    {
        if (result is DismNative.Cancelled or DismNative.Aborted)
        {
            cancellation.ThrowIfCancellationRequested();
        }

        return result >= 0 ? result : throw new InvalidOperationException(Explain(result));
    }

    internal static string Explain(int code) => unchecked((uint)code) switch
    {
        0x800702E4 or 0x80070005 => FeatureStepHandler.NeedsRights,
        0x800F081F or 0x800F0906 or 0x800F0907 => "Windows could not get the files it needs from Windows Update. Check the connection and that Windows Update works, then try again.",
        0x800F0954 => "The update server of your organisation does not offer these files.",
        0x800F0830 or 0x800F0922 => "Windows could not finish and took the change back.",
        0x80070BC9 or 0x800F082F => "Windows has other changes that wait for a restart. Restart first, then try again.",
        0x8007045B => "Windows is shutting down.",
        0x800F0818 or 0x80073712 => "The store of Windows files is damaged. Run the repair of the Windows files first.",
        _ => new Win32Exception(code).Message + $" (0x{code:X8})",
    };
}
