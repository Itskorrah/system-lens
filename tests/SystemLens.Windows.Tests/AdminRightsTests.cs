using System.Diagnostics;
using System.Globalization;
using SystemLens.Windows.Actions;
using SystemLens.Windows.Machine;

namespace SystemLens.Windows.Tests;

[Collection(DesktopTests.Name)]
public class AdminRightsTests
{
    [Fact]
    public void Rights_can_be_had_only_when_they_are_not_there()
    {
        var rights = new AdminRights();
        Assert.False(rights is { Has: true, CanGet: true });
        Assert.InRange(AdminRights.ReadElevation(), 1, 3);
    }

    [Fact]
    public void Waits_for_the_copy_before_it()
    {
        using Process earlier = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 2 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        AdminRights.WaitForEarlier([AdminRights.Argument, earlier.Id.ToString(CultureInfo.InvariantCulture)]);
        Assert.True(earlier.HasExited);
        AdminRights.WaitForEarlier([AdminRights.Argument, earlier.Id.ToString(CultureInfo.InvariantCulture)]);
        AdminRights.WaitForEarlier([AdminRights.Argument, "nonsense"]);
        AdminRights.WaitForEarlier([AdminRights.Argument]);
    }

    [Fact]
    public void The_desktop_opens_what_it_is_asked_to()
    {
        if (new WindowsTasks().Shell() is null)
        {
            Assert.Skip("Nobody shows a desktop here.");
        }

        for (int i = 0; i < 40 && !DesktopShell.IsThere(); i++)
        {
            Thread.Sleep(500); // Another test may have restarted the desktop just before, and checks that it comes back.
        }

        if (!DesktopShell.IsThere())
        {
            Assert.Skip("This machine has a taskbar, but no desktop that opens something.");
        }

        string file = Path.Combine(Path.GetTempPath(), "systemlens-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Null(DesktopShell.WhyNot(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c type nul > \"{file}\"", isHidden: true));
            for (int i = 0; i < 100 && !File.Exists(file); i++)
            {
                Thread.Sleep(50);
            }

            Assert.True(File.Exists(file));
        }
        finally
        {
            for (int i = 0; ; i++)
            {
                try
                {
                    File.Delete(file);
                    break;
                }
                catch (IOException) when (i < 100)
                {
                    Thread.Sleep(50); // The file can be seen a moment before the program that made it lets go.
                }
            }
        }
    }
}
