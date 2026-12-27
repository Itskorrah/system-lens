using SystemLens.Core.Settings;

namespace SystemLens.App.Demo;

/// <summary>Uses the real list of settings, on a PC with made-up values. One is managed and one holds something unknown, so both can be seen.</summary>
internal sealed class DemoSettings : IWindowsSettings
{
    private readonly Dictionary<string, int> _stored = new()
    {
        ["taskbar-search"] = 2,
        ["explorer-extensions"] = 1,
        ["explorer-hidden-files"] = 2,
        ["privacy-online-speech"] = 1,
        ["privacy-app-launches"] = 0,
        ["notifications-usb"] = 4,
    };

    public int Build => 26200;

    public StoredValue Read(WindowsSetting setting) => _stored.TryGetValue(setting.Id, out int number) ? new StoredValue(StoredKind.Number, number) : StoredValue.NotSet;

    public IReadOnlyList<StoredValue> ReadPolicy(SettingPolicy policy) => policy.Value == "HideRecommendedSection" ? [new StoredValue(StoredKind.Number, 1)] : [];

    public PowerTimes ReadPower(PowerReading reading) =>
        reading == PowerReading.Screen ? new PowerTimes(900, null, 600, null, false, false) : new PowerTimes(0, null, 1800, null, false, false);

    public IReadOnlyList<string> Write(WindowsSetting setting, int number)
    {
        _stored[setting.Id] = number;
        return [];
    }

    public void Clear(WindowsSetting setting, IReadOnlyList<string> madeKeys) => _stored.Remove(setting.Id);
}
