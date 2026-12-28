using System.Windows.Threading;
using SystemLens.App.Demo;
using SystemLens.App.Services;
using SystemLens.App.ViewModels;

[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace SystemLens.App.Tests;

/// <summary>One interface thread with one application object, because WPF allows only one per process.</summary>
internal static class Ui
{
    private static readonly Lazy<Dispatcher> Thread = new(Start);

    public static Task Run(Func<Task> test) => Thread.Value.InvokeAsync(test).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(60));

    /// <summary>A shell on the demo PC, so no test reads or changes the computer it runs on.</summary>
    public static Task WithDemo(Func<ShellViewModel, AppServices, Task> test) => Run(async () =>
    {
        AppServices services = DemoMachine.Create(Dispatcher.CurrentDispatcher);
        try
        {
            var shell = new ShellViewModel(services);
            await shell.State.RefreshAsync();
            await test(shell, services);
        }
        finally
        {
            services.Dispose();
            System.IO.Directory.Delete(services.DataFolder, recursive: true);
        }
    });

    public static async Task Until(Func<bool> condition)
    {
        // Scans run below normal priority, so on a busy machine even a small one can wait for many seconds.
        for (int i = 0; i < 1200 && !condition(); i++)
        {
            await Task.Delay(25);
        }

        Assert.True(condition(), "Timed out waiting.");
    }

    private static Dispatcher Start()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            try
            {
                var app = new App { OpensOnStartup = false };
                app.InitializeComponent();
                app.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown; // After loading, because the markup sets it too.
            }
            catch (Exception ex)
            {
                ready.SetException(ex);
                return;
            }

            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    }
}
