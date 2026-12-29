using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using SystemLens.Core.Settings;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Settings;

/// <summary>How a service starts. Only the services named in the list of settings come here. 12 stands for "with Windows, but a little later".</summary>
internal static class ServiceStarts
{
    private const int Automatic = 2;
    private const int Later = 12;

    public static StoredValue Read(string service)
    {
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + service);
        return key?.GetValue("Start") switch
        {
            null => new StoredValue(StoredKind.NotHere),
            Automatic when key.GetValue("DelayedAutostart") is int and not 0 => new StoredValue(StoredKind.Number, Later),
            int start => new StoredValue(StoredKind.Number, start),
            _ => new StoredValue(StoredKind.Other),
        };
    }

    public static unsafe void Write(string service, int start)
    {
        nint manager = ServiceNative.OpenManager(0, 0, ServiceNative.Connect);
        nint handle = manager == 0 ? 0 : ServiceNative.Open(manager, service, ServiceNative.ChangeConfig);
        try
        {
            if (handle == 0)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            const uint Same = 0xFFFFFFFF;
            if (ServiceNative.Change(handle, Same, (uint)(start == Later ? Automatic : start), Same, 0, 0, 0, 0, 0, 0, 0) == 0)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            if (start is Automatic or Later)
            {
                int isLater = start == Later ? 1 : 0;
                if (ServiceNative.ChangeMore(handle, ServiceNative.DelayedStart, &isLater) == 0)
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                }
            }
        }
        finally
        {
            if (handle != 0)
            {
                _ = ServiceNative.Close(handle);
            }

            if (manager != 0)
            {
                _ = ServiceNative.Close(manager);
            }
        }
    }
}
