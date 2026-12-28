using SystemLens.Core.Devices;
using SystemLens.Core.Diagnostics;
using SystemLens.Core.Diagnostics.Rules;
using SystemLens.Core.Machine;

namespace SystemLens.Core.Tests;

public class DeviceTests
{
    private static DeviceInfo Device(string name, int? problem = 0, bool software = false) => new() { Name = name, Problem = problem, IsSoftware = software };

    private static Finding[] Evaluate(params DeviceInfo[]? devices) => [.. new DeviceProblemRule().Evaluate(new SystemFacts
    {
        Now = DateTimeOffset.UnixEpoch,
        Machine = new MachineProfile { OperatingSystem = new OperatingSystemInfo("Windows 11", "25H2", 26200, 1, "x64", null, DateTimeOffset.UnixEpoch) },
        Devices = devices,
    })];

    [Fact]
    public void Every_code_is_explained_and_only_real_faults_are_problems()
    {
        for (int code = 1; code <= 60; code++)
        {
            DeviceProblem problem = DeviceProblems.Explain(code);
            Assert.NotEqual(DeviceState.Works, problem.State);
            Assert.NotEmpty(problem.Title);
            Assert.NotEmpty(problem.Meaning);
        }

        Assert.All([0, 14, 21, 22, 29, 38, 45, 46, 47, 51, 53], code => Assert.False(DeviceProblems.Explain(code).IsProblem));
        Assert.All([10, 28, 31, 39, 43, 48, 52, 99], code => Assert.True(DeviceProblems.Explain(code).IsProblem));
        Assert.False(DeviceProblems.Explain(null).IsProblem);
    }

    [Fact]
    public void Nobody_is_told_to_turn_a_protection_off() =>
        Assert.All([48, 52], code => Assert.Contains("Do not turn the", DeviceProblems.Explain(code).Meaning, StringComparison.Ordinal));

    [Fact]
    public void Equal_devices_are_one_row_and_parted_by_what_they_need()
    {
        DeviceReport report = DeviceReport.Of([Device("Core"), Device("Core"), Device("Reader", 28), Device("Camera", 22), Device("Printer", 14), Device("Stick", 45), Device("Secret", null)]);
        Assert.Equal("Reader", Assert.Single(report.Problems).Device.Name);
        Assert.Equal(["Camera", "Printer"], report.Quiet.Select(r => r.Device.Name));
        Assert.Equal(6, report.All.Count);
        Assert.Equal(2, report.All.Single(r => r.Device.Name == "Core").Count);
    }

    [Fact]
    public void An_old_driver_a_device_that_is_off_and_one_made_by_software_are_no_finding()
    {
        Assert.Empty(Evaluate(Device("Board") with { DriverDate = new DateOnly(2006, 6, 21) }, Device("Camera", 22), Device("VPN adapter", 31, software: true)));
        Assert.Empty(Evaluate());
    }

    [Fact]
    public void A_device_without_a_driver_is_a_finding_with_its_code()
    {
        Finding finding = Assert.Single(Evaluate(Device("Reader", 28), Device("Reader", 28)));
        Assert.Equal("2 devices have no driver", finding.Title);
        Assert.Contains("code 28", Assert.Single(finding.Evidence), StringComparison.Ordinal);
        Assert.Equal("2 devices report a problem", Assert.Single(Evaluate(Device("Reader", 28), Device("Wi-Fi", 10))).Title);
    }

    [Fact]
    public void A_list_that_could_not_be_read_is_not_an_empty_one()
    {
        Assert.Empty(Evaluate(null));
        var facts = new SystemFacts { Now = default, Machine = new MachineProfile { OperatingSystem = new OperatingSystemInfo("Windows 11", "25H2", 26200, 1, "x64", null, default) } };
        Assert.Equal("devices", new DeviceProblemRule().Missing(facts));
        Assert.Null(new DeviceProblemRule().Missing(facts with { Devices = [] }));
    }
}
