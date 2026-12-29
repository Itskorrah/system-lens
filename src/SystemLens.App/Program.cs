using System.Runtime.CompilerServices;
using SystemLens.App.Services;
using SystemLens.Core.Actions;

namespace SystemLens.App;

/// <summary>One program with two ways to run: the window, or the small part that waits for games. The second never loads what draws windows.</summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args) => args.Contains(AutoStartStepHandler.Argument) ? BackgroundHost.Run(args.Contains("--demo")) : OpenWindow();

    // Its own method, because calling it is what loads the interface library.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int OpenWindow()
    {
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
