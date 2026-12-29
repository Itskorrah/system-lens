using System.Runtime.InteropServices;
using System.Text;

namespace SystemLens.Windows.Native;

/// <summary>Which program file a process runs. Windows answers from its own list, so the process is not opened, whoever it belongs to.</summary>
internal static unsafe partial class ProgramNative
{
    private const int SystemProcessIdInformation = 88;
    private const int LongestPath = 32_767;

    /// <summary>Null when the process is gone or its program lies on a network drive.</summary>
    public static string? PathOf(int process)
    {
        char[] name = System.Buffers.ArrayPool<char>.Shared.Rent(LongestPath);
        try
        {
            fixed (char* buffer = name)
            {
                var question = new ProcessName { Process = process, MaximumLength = (ushort)((LongestPath - 1) * sizeof(char)), Buffer = buffer };
                return Ntdll.NtQuerySystemInformation(SystemProcessIdInformation, (byte*)&question, (uint)sizeof(ProcessName), out _) == 0 && question.Length > 0
                    ? WithDrive(new string(buffer, 0, question.Length / sizeof(char))) : null;
            }
        }
        finally
        {
            System.Buffers.ArrayPool<char>.Shared.Return(name);
        }
    }

    /// <summary>The processes that run a program with this file name.</summary>
    public static List<int> ProcessesOf(string program)
    {
        var found = new List<int>();
        Visit(p =>
        {
            char* name = *(char**)((byte*)p + 64);
            if (name is not null && new ReadOnlySpan<char>(name, *(ushort*)((byte*)p + 56) / sizeof(char)).Equals(program, StringComparison.OrdinalIgnoreCase))
            {
                found.Add((int)*(long*)((byte*)p + 80));
            }
        });
        return found;
    }

    /// <summary>When each running process was started, by its number.</summary>
    public static Dictionary<int, long> Started()
    {
        var found = new Dictionary<int, long>();
        Visit(p =>
        {
            // One without threads has ended, and is listed only because somebody still holds on to it.
            if (*(uint*)((byte*)p + 4) > 0)
            {
                found[(int)*(long*)((byte*)p + 80)] = *(long*)((byte*)p + 32);
            }
        });
        return found;
    }

    private static void Visit(Action<nint> look)
    {
        // Offsets follow the 64-bit SYSTEM_PROCESS_INFORMATION, as in WindowsTelemetrySource.
        byte[] list = GC.AllocateUninitializedArray<byte>(1 << 20, pinned: true); // The names in it are pointers into it.
        while (true)
        {
            fixed (byte* start = list)
            {
                int status = Ntdll.NtQuerySystemInformation(Ntdll.SystemProcessInformation, start, (uint)list.Length, out uint needed);
                if (status == Ntdll.StatusInfoLengthMismatch)
                {
                    list = GC.AllocateUninitializedArray<byte>((int)needed + (256 * 1024), pinned: true);
                    continue;
                }

                for (byte* p = start; status == 0; p += *(uint*)p)
                {
                    look((nint)p);
                    if (*(uint*)p == 0)
                    {
                        break;
                    }
                }

                return;
            }
        }
    }

    /// <summary>From \Device\HarddiskVolume3\Games to C:\Games.</summary>
    private static string? WithDrive(string path)
    {
        char* target = stackalloc char[512];
        foreach (string root in Environment.GetLogicalDrives())
        {
            string drive = root.TrimEnd('\\');
            if (QueryDosDevice(drive, target, 512) != 0 && new string(target) is { Length: > 0 } device && path.StartsWith(device + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return new StringBuilder(drive).Append(path.AsSpan(device.Length)).ToString();
            }
        }

        return null;
    }

    [LibraryImport("kernel32", EntryPoint = "QueryDosDeviceW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint QueryDosDevice(string device, char* target, uint size);

    /// <summary>SYSTEM_PROCESS_ID_INFORMATION</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessName
    {
        public nint Process;
        public ushort Length;
        public ushort MaximumLength;
        public char* Buffer;
    }
}
