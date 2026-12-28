namespace SystemLens.Windows.Tests;

/// <summary>
/// Tests that change real system state run only where that state is thrown away afterwards. CI sets the
/// variable on its virtual machines. Never set it on a computer someone uses.
/// </summary>
public sealed class DisposableMachineFactAttribute : FactAttribute
{
    public DisposableMachineFactAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? file = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int line = -1)
        : base(file, line)
    {
        if (Environment.GetEnvironmentVariable("SYSTEMLENS_DISPOSABLE_MACHINE") != "1")
        {
            Skip = "Changes real system state. Runs only on disposable machines.";
        }
    }
}

public sealed class DisposableMachineTheoryAttribute : TheoryAttribute
{
    public DisposableMachineTheoryAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? file = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int line = -1)
        : base(file, line) => Skip = new DisposableMachineFactAttribute().Skip;
}
