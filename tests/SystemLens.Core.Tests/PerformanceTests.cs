using SystemLens.Core.Telemetry;

namespace SystemLens.Core.Tests;

public class PerformanceTests
{
    [Theory]
    [InlineData("0 C:", 0, "C:")]
    [InlineData("12 D: E:", 12, "D: E:")]
    [InlineData("3", 3, "")]
    public void A_drive_is_known_by_its_number(string counter, int number, string letters) => Assert.Equal((number, letters), DriveLoad.Parse(counter));

    [Theory]
    [InlineData("_Total")]
    [InlineData("")]
    public void The_total_is_not_a_drive(string counter) => Assert.Null(DriveLoad.Parse(counter));

    [Fact]
    public void Engines_add_up_over_processes_and_not_over_engines()
    {
        var cards = CardLoad.ByCard(new Dictionary<string, double>
        {
            ["pid_10_luid_0x0_0xA_phys_0_eng_0_engtype_3D"] = 20,
            ["pid_11_luid_0x0_0xA_phys_0_eng_0_engtype_3D"] = 15,
            ["pid_10_luid_0x0_0xA_phys_0_eng_1_engtype_VideoDecode"] = 5,
            ["pid_10_luid_0x0_0xA_phys_0_eng_2_engtype_VideoDecode"] = 60,
            ["pid_10_luid_0x0_0xB_phys_0_eng_0_engtype_3D"] = 130,
            ["something else"] = 99,
        });

        Assert.Equal(2, cards.Count);
        Assert.Equal(35, cards["luid_0x0_0xA"]["3D"]);
        Assert.Equal(60, cards["luid_0x0_0xA"]["VideoDecode"]);
        Assert.Equal(100, cards["luid_0x0_0xB"]["3D"]);
        Assert.Equal(60, new CardLoad("a", "Card", cards["luid_0x0_0xA"], null, null).BusyPercent);
        Assert.Null(new CardLoad("a", "Card", new Dictionary<string, double>(), null, null).BusyPercent); // Not known, which is not zero.
    }

    [Fact]
    public void Engines_have_plain_names()
    {
        Assert.Equal("Playing video", EngineNames.Of("VideoDecode"));
        Assert.Equal("Compute 0", EngineNames.Of("Compute_0"));
    }
}
