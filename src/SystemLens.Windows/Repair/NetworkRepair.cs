using System.Globalization;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using SystemLens.Core.Actions;
using SystemLens.Core.Connection;
using SystemLens.Core.Repair;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Repair;

/// <summary>
/// Lets the network decide again about addresses, gateways and name servers, turns the proxy off, forgets stored lookups and
/// renews the lease. It touches only connected adapters made of hardware, because virtual ones often need their fixed address.
/// </summary>
public sealed class NetworkRepair : IRepair
{
    private readonly INameServers _names;
    private readonly Func<Guid, bool> _belongs;

    public NetworkRepair(INameServers names)
        : this(names, id => ConnectionNative.IsHardware(id) == true)
    {
    }

    internal NetworkRepair(INameServers names, Func<Guid, bool> belongs) => (_names, _belongs) = (names, belongs);

    public RepairKind Kind => RepairKind.Network;

    public StepState Look()
    {
        Saved now = Read();
        string[] fixedOnes = [.. now.Adapters.Where(a => a.Addresses.Length > 0).Select(a => a.Name + ": fixed address"), .. now.Adapters.Where(a => a.Names != "|").Select(a => a.Name + ": own DNS servers"), .. now.UsesProxy ? ["Proxy on"] : Array.Empty<string>()];
        return new StepState(JsonSerializer.Serialize(now), fixedOnes.Length == 0 ? "Automatic already" : string.Join(", ", fixedOnes));
    }

    public bool IsDone(StepState before, StepState now) => JsonSerializer.Deserialize<Saved>(now.Token) is { UsesProxy: false } state && state.Adapters.All(a => a is { Addresses.Length: 0, Names: "|" });

    public string? WhyNot() => !Environment.IsPrivilegedProcess ? RepairStepHandler.NeedsRights
        : _names.IsManaged ? NameServerStepHandler.Managed + " So this PC is looked after, and SystemLens leaves its network alone."
        : Read().Adapters.Select(a => NameServerStepHandler.WhyNot(_names, a.Id)).FirstOrDefault(r => r is not null);

    public string? Save() => JsonSerializer.Serialize(Read());

    public StepOutcome Run(string? saved, IProgress<string> activity, CancellationToken cancellation)
    {
        Saved before = JsonSerializer.Deserialize<Saved>(saved!)!;
        bool restart = false;
        try
        {
            foreach (Adapter adapter in before.Adapters)
            {
                activity.Report("Resetting " + adapter.Name);
                _names.Write(adapter.Id, new NameServerSetup("", ""));
                restart |= adapter.Addresses.Length > 0 && Call(adapter.Id, "EnableDHCP");
            }

            if (before.UsesProxy)
            {
                NameServerNative.WriteProxyFlags(NameServerNative.Direct | NameServerNative.FindsItself);
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            throw new StoppedHalfwayException("Not everything could be reset. Undo puts the earlier settings back. " + ex.Message, ex);
        }

        activity.Report("Asking for a fresh address");
        string[] silent = [.. before.Adapters.Where(a => !TryRenew(a.Id)).Select(a => a.Name)];
        activity.Report("Clearing the stored lookups");
        Forget();
        return new StepOutcome(saved, "Done." + (silent.Length > 0 ? $" No router gave {string.Join(", ", silent)} a fresh address yet." : " Now see whether the connection works, for example with the test on the page Connection.") + (restart ? " Restart Windows to finish." : ""));
    }

    public void PutBack(string saved, IProgress<string> activity, CancellationToken cancellation)
    {
        if (Parse(saved) is not { } before)
        {
            throw new InvalidOperationException("The record of this change is damaged, so SystemLens cannot undo it.");
        }

        if (!Environment.IsPrivilegedProcess)
        {
            throw new UnauthorizedAccessException(RepairStepHandler.NeedsRights);
        }

        Saved now = Read();
        if (!IsDone(new StepState("", ""), new StepState(JsonSerializer.Serialize(now), "")) && !IsPartWay(before, now))
        {
            throw new ChangedSinceException("The network settings were changed after the reset.");
        }

        foreach (Adapter adapter in before.Adapters)
        {
            activity.Report("Putting back " + adapter.Name);
            if (!now.Adapters.Any(a => a.Id == adapter.Id))
            {
                throw new InvalidOperationException($"{adapter.Name} is not connected. Connect it and try again.");
            }

            if (adapter.Addresses.Length > 0)
            {
                _ = Call(adapter.Id, "EnableStatic", ("IPAddress", adapter.Addresses), ("SubnetMask", adapter.Masks));
                if (adapter.Gateways.Length > 0)
                {
                    _ = Call(adapter.Id, "SetGateways", ("DefaultIPGateway", adapter.Gateways), ("GatewayCostMetric", adapter.Costs));
                }
            }

            _names.Write(adapter.Id, NameServerSetup.Parse(adapter.Names)!);
        }

        if (before.UsesProxy)
        {
            NameServerNative.WriteProxyFlags(before.Proxy!.Value);
        }

        Forget();
    }

    /// <summary>After a reset that stopped in the middle, each adapter is either as before or automatic.</summary>
    private static bool IsPartWay(Saved before, Saved now) => (now.Proxy == before.Proxy || !now.UsesProxy) && now.Adapters.All(a =>
        before.Adapters.FirstOrDefault(b => b.Id == a.Id) is { } old && (a.Names == old.Names || a.Names == "|") && (a.Addresses.Length == 0 || a.Addresses.SequenceEqual(old.Addresses)));

    /// <summary>The record lies in a file that other programs can edit, so only addresses are accepted.</summary>
    internal static Saved? Parse(string saved)
    {
        try
        {
            static bool AreV4(string[] all) => all.All(a => IPAddress.TryParse(a, out IPAddress? address) && address.AddressFamily == AddressFamily.InterNetwork);
            return JsonSerializer.Deserialize<Saved>(saved) is { Adapters: not null } read && read.Proxy is null or <= 15 && read.Adapters.All(a => Guid.TryParse(a.Id, out _) && a.Addresses.Length == a.Masks.Length
                && AreV4(a.Addresses) && AreV4(a.Masks) && AreV4(a.Gateways) && a.Costs.Length == a.Gateways.Length && NameServerSetup.Parse(a.Names) is not null) ? read : null;
        }
        catch (Exception ex) when (ex is JsonException or NullReferenceException or ArgumentNullException)
        {
            return null;
        }
    }

    private Saved Read()
    {
        var adapters = new List<Adapter>();
        using var search = new ManagementObjectSearcher("SELECT * FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled = TRUE");
        using ManagementObjectCollection rows = search.Get();
        foreach (ManagementBaseObject row in rows)
        {
            using (row)
            {
                if (row["SettingID"] is string text && Guid.TryParse(text, out Guid id) && _belongs(id) && _names.Read(id.ToString("B")) is { } names)
                {
                    bool isFixed = row["DHCPEnabled"] is false;
                    var pairs = ((string[]?)row["IPAddress"] ?? []).Zip((string[]?)row["IPSubnet"] ?? []).Where(p => p.First.Contains('.', StringComparison.Ordinal)).ToArray();
                    var gateways = ((string[]?)row["DefaultIPGateway"] ?? []).Zip((ushort[]?)row["GatewayCostMetric"] ?? []).Where(p => p.First.Contains('.', StringComparison.Ordinal)).ToArray();
                    adapters.Add(new Adapter(id.ToString("B"), row["Description"] as string ?? "Network adapter", isFixed ? [.. pairs.Select(p => p.First)] : [], isFixed ? [.. pairs.Select(p => p.Second)] : [],
                        isFixed ? [.. gateways.Select(g => g.First)] : [], isFixed ? [.. gateways.Select(g => (int)g.Second)] : [], names.Token));
                }
            }
        }

        return new Saved([.. adapters.OrderBy(a => a.Id, StringComparer.Ordinal)], NameServerNative.ReadProxyFlags());
    }

    /// <returns>Whether Windows wants a restart.</returns>
    private static bool Call(string adapterId, string method, params (string Name, object Value)[] values)
    {
        using var search = new ManagementObjectSearcher($"SELECT * FROM Win32_NetworkAdapterConfiguration WHERE SettingID = '{Guid.Parse(adapterId).ToString("B").ToUpperInvariant()}'");
        using ManagementObjectCollection rows = search.Get();
        using ManagementObject row = rows.Cast<ManagementObject>().FirstOrDefault() ?? throw new InvalidOperationException("Windows no longer has this adapter.");
        using ManagementBaseObject? input = values.Length > 0 ? row.GetMethodParameters(method) : null;
        foreach ((string name, object value) in values)
        {
            input![name] = value is int[] costs ? Array.ConvertAll(costs, c => (ushort)c) : value;
        }

        using ManagementBaseObject answer = row.InvokeMethod(method, input, null) ?? throw new InvalidOperationException("Windows gave no answer about the adapter.");
        return Convert.ToUInt32(answer["ReturnValue"], CultureInfo.InvariantCulture) switch
        {
            0 => false,
            1 => true,
            var code => throw new InvalidOperationException($"Windows refused to change the adapter (code {code})."),
        };
    }

    private static bool TryRenew(string adapterId)
    {
        try
        {
            _ = Call(adapterId, "RenewDHCPLease");
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ManagementException or COMException)
        {
            return false;
        }
    }

    private static void Forget()
    {
        try
        {
            using var cache = new ManagementClass(@"\\.\root\StandardCimv2", "MSFT_DNSClientCache", null);
            using ManagementBaseObject? nothing = cache.InvokeMethod("Clear", (ManagementBaseObject?)null, null); // Windows answers with nothing at all, which the shorter call cannot take.
        }
        catch (Exception ex) when (ex is ManagementException or COMException)
        {
            // The answers there run out by themselves, most of them within an hour.
        }
    }

    internal sealed record Saved(Adapter[] Adapters, uint? Proxy)
    {
        [System.Text.Json.Serialization.JsonIgnore]
        public bool UsesProxy => Proxy is { } flags && (flags & (NameServerNative.NamedProxy | NameServerNative.Script)) != 0;
    }

    internal sealed record Adapter(string Id, string Name, string[] Addresses, string[] Masks, string[] Gateways, int[] Costs, string Names);
}
