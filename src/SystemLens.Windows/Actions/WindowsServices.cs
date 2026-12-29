using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using SystemLens.Core.Machine;
using SystemLens.Core.Services;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Actions;

/// <summary>Lists the services of Windows and starts or stops one of them.</summary>
public sealed unsafe class WindowsServices : IServiceControl
{
    private const int MostConfiguration = 8192; // Windows never needs more for one service.

    /// <summary>What rarely changes. Asking for it takes much longer than for the state of all services together.</summary>
    private readonly ConcurrentDictionary<string, (long At, ServiceEntry Entry)> _known = new(StringComparer.OrdinalIgnoreCase);

    public bool MayChange => Environment.IsPrivilegedProcess;

    public IReadOnlyList<ServiceEntry>? Read()
    {
        nint manager = ServiceNative.OpenManager(0, 0, ServiceNative.Connect | ServiceNative.Enumerate);
        if (manager == 0)
        {
            return null;
        }

        try
        {
            var services = new List<ServiceEntry>(400);
            byte[] buffer = GC.AllocateUninitializedArray<byte>(256 * 1024); // The most that one call gives.
            uint resume = 0;
            bool isMore = true;
            fixed (byte* start = buffer)
            {
                while (isMore)
                {
                    isMore = ServiceNative.List(manager, 0, ServiceNative.AllWin32, ServiceNative.AnyState, start, (uint)buffer.Length, out _, out uint count, ref resume, 0) == 0;
                    if (isMore && (Marshal.GetLastPInvokeError() != ServiceNative.MoreData || count == 0))
                    {
                        return null; // Half a list would hide what needs a service.
                    }

                    for (uint i = 0; i < count; i++)
                    {
                        ServiceNative.Listed listed = ((ServiceNative.Listed*)start)[i];
                        if ((listed.Status.Type & (ServiceNative.PerUser | ServiceNative.PerUserCopy)) != ServiceNative.PerUser) // Only the pattern for the copies, which never runs itself.
                        {
                            services.Add(WithConfiguration(manager, new string(listed.Name), new string(listed.DisplayName), listed.Status));
                        }
                    }
                }
            }

            return services;
        }
        finally
        {
            _ = ServiceNative.Close(manager);
        }
    }

    public ServiceEntry? Read(string name)
    {
        nint manager = ServiceNative.OpenManager(0, 0, ServiceNative.Connect);
        if (manager == 0)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        nint service = ServiceNative.Open(manager, name, ServiceNative.QueryStatus);
        try
        {
            if (service == 0)
            {
                return Marshal.GetLastPInvokeError() == ServiceNative.NoSuchService ? null : throw Failure();
            }

            ServiceNative.StatusOfProcess status;
            return ServiceNative.Status(service, 0, &status, (uint)sizeof(ServiceNative.StatusOfProcess), out _) == 0 ? throw Failure() : WithConfiguration(manager, name, "", status);
        }
        finally
        {
            Close(service, manager);
        }
    }

    public void Start(string name) => With(name, ServiceNative.MayStart, service =>
    {
        if (ServiceNative.Start(service, 0, 0) == 0 && Marshal.GetLastPInvokeError() != ServiceNative.AlreadyRunning)
        {
            throw Failure();
        }
    });

    public void Stop(string name) => With(name, ServiceNative.MayStop, service =>
    {
        uint* status = stackalloc uint[7];
        if (ServiceNative.Control(service, ServiceNative.ControlStop, status) == 0 && Marshal.GetLastPInvokeError() != ServiceNative.NotRunning)
        {
            throw Failure();
        }
    });

    private static void With(string name, uint access, Action<nint> act)
    {
        nint manager = ServiceNative.OpenManager(0, 0, ServiceNative.Connect);
        if (manager == 0)
        {
            throw Failure();
        }

        nint service = ServiceNative.Open(manager, name, access);
        try
        {
            if (service == 0)
            {
                throw Failure();
            }

            act(service);
        }
        finally
        {
            Close(service, manager);
        }
    }

    private static void Close(nint service, nint manager)
    {
        if (service != 0)
        {
            _ = ServiceNative.Close(service);
        }

        _ = ServiceNative.Close(manager);
    }

    private static Exception Failure() => Marshal.GetLastPInvokeError() is var error && error == 5 ? new UnauthorizedAccessException(ServiceStepHandler.NeedsRights) : new Win32Exception(error);

    private ServiceEntry WithConfiguration(nint manager, string name, string displayName, ServiceNative.StatusOfProcess status)
    {
        long now = Environment.TickCount64;
        if (!_known.TryGetValue(name, out (long At, ServiceEntry Entry) known) || now - known.At > 30_000)
        {
            known = (now, ReadConfiguration(manager, name, displayName));
            _known[name] = known;
        }

        return known.Entry with
        {
            State = status.State switch { 1 => ServiceState.Stopped, 2 => ServiceState.Starting, 3 => ServiceState.Stopping, 4 => ServiceState.Running, 5 or 6 or 7 => ServiceState.Paused, _ => ServiceState.Unknown },
            ProcessId = (int)status.ProcessId,
            AcceptsStop = (status.Accepts & ServiceNative.AcceptsStop) != 0,
            IsPerUser = (status.Type & ServiceNative.PerUserCopy) != 0,
        };
    }

    /// <summary>A few services do not even let administrators read this. Then only the name is known.</summary>
    private static ServiceEntry ReadConfiguration(nint manager, string name, string displayName)
    {
        var entry = new ServiceEntry(name, displayName.Length > 0 ? displayName : name, ServiceState.Unknown, 0, false);
        nint service = ServiceNative.Open(manager, name, ServiceNative.QueryConfig);
        if (service == 0)
        {
            return entry;
        }

        try
        {
            byte* data = stackalloc byte[MostConfiguration];
            if (ServiceNative.Config(service, data, MostConfiguration, out _) != 0)
            {
                var configuration = (ServiceNative.Configuration*)data;
                string command = new(configuration->Path);
                entry = entry with
                {
                    DisplayName = new string(configuration->DisplayName) is { Length: > 0 } shown ? shown : entry.DisplayName,
                    Start = configuration->StartType switch { 0 or 1 or 2 => ServiceStart.Automatic, 3 => ServiceStart.WhenNeeded, 4 => ServiceStart.Disabled, _ => ServiceStart.Unknown },
                    Account = new string(configuration->Account) is { Length: > 0 } account ? account : null,
                    Path = CommandLine.ExecutablePath(command, File.Exists),
                    Needs = Names(configuration->Needs),
                };
            }

            if (ServiceNative.MoreConfig(service, ServiceNative.Description, data, MostConfiguration, out _) != 0 && *(char**)data is var text && text is not null)
            {
                entry = entry with { Description = new string(text) is { Length: > 0 } described ? described.Trim() : null };
            }

            if (entry.Start == ServiceStart.Automatic && ServiceNative.MoreConfig(service, ServiceNative.DelayedStart, data, MostConfiguration, out _) != 0 && *(int*)data != 0)
            {
                entry = entry with { Start = ServiceStart.AutomaticLater };
            }

            return entry;
        }
        finally
        {
            _ = ServiceNative.Close(service);
        }
    }

    /// <summary>One after the other, with an empty one at the end. A plus sign marks a group instead of a service.</summary>
    private static List<string> Names(char* list)
    {
        var names = new List<string>();
        while (list is not null && *list != 0)
        {
            string name = new(list);
            list += name.Length + 1;
            if (name[0] != '+')
            {
                names.Add(name);
            }
        }

        return names;
    }
}
