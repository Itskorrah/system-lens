namespace SystemLens.Core;

/// <summary>Where a value comes from. The interface always says it, so that a conclusion never looks like a reading.</summary>
public enum Basis
{
    /// <summary>Nobody gave the value. It is shown as unknown, never as zero.</summary>
    Unknown,
    /// <summary>SystemLens counted or timed it on this PC.</summary>
    Measured,
    /// <summary>Windows, the firmware or a driver says so.</summary>
    Reported,
    /// <summary>Worked out from other values, so another explanation is possible.</summary>
    Inferred,
}
