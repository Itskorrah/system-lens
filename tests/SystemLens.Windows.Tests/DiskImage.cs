using System.Diagnostics;
using System.IO;

namespace SystemLens.Windows.Tests;

/// <summary>A real second drive on a temporary machine: a small disk image with its own letter and file system.</summary>
internal sealed class DiskImage : IDisposable
{
    private readonly string _folder;
    private readonly string _image;
    private bool _attached;

    /// <param name="format">What diskpart is told to make, for example "fs=exfat".</param>
    public DiskImage(string folder, string format, int megabytes = 64)
    {
        _folder = folder;
        _image = Path.Combine(folder, "disk.vhd");
        char letter = "STUVWXY".First(c => !Directory.Exists(c + @":\"));
        Root = letter + @":\";
        DiskPart($"create vdisk file=\"{_image}\" maximum={megabytes} type=fixed", $"select vdisk file=\"{_image}\"", "attach vdisk", "create partition primary", $"format {format} quick label=SLTEST", $"assign letter={letter}");
        _attached = true;
    }

    public string Root { get; }

    /// <summary>Like pulling out a USB drive without asking Windows first.</summary>
    public void PullOut()
    {
        _attached = false;
        DiskPart($"select vdisk file=\"{_image}\"", "detach vdisk");
    }

    public void Dispose()
    {
        if (_attached)
        {
            PullOut();
        }
    }

    private void DiskPart(params string[] lines)
    {
        string script = Path.Combine(_folder, "diskpart.txt");
        File.WriteAllLines(script, lines);
        using Process process = Process.Start(new ProcessStartInfo("diskpart.exe", ["/s", script]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, output);
    }
}
