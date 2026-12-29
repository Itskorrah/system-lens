using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using SystemLens.App.Controls;
using SystemLens.App.ViewModels;

namespace SystemLens.App.Tests;

/// <summary>Use without a mouse, without seeing the screen, and on a small screen.</summary>
public class AccessTests
{
    private static Window Offscreen(object content) => new() { Content = content, Left = -4000, Width = 400, Height = 300, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };

    private static async Task Idle() => await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

    /// <summary>Listens the way a screen reader does, through Windows and from another thread.</summary>
    [Fact]
    public Task News_reaches_a_screen_reader() => Ui.Run(async () =>
    {
        var text = new LiveText { Text = "There from the start" };
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        Window window = Offscreen(text);
        window.Show();
        nint handle = new WindowInteropHelper(window).Handle;
        var heard = new ConcurrentQueue<string>();
        AutomationEventHandler listener = (sender, _) => heard.Enqueue(((AutomationElement)sender).Current.Name);
        await Idle(); // Windows cannot look into a window that is still being drawn for the first time.
        AutomationElement seen = await Task.Run(() => AutomationElement.FromHandle(handle));
        try
        {
            await Task.Run(() => Automation.AddAutomationEventHandler(AutomationElementIdentifiers.LiveRegionChangedEvent, seen, TreeScope.Subtree, listener));
            await Ui.Until(() => AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)); // Windows tells the app a moment later that somebody listens.
            text.Text = "First";
            await Ui.Until(() => heard.Contains("First"));

            // Quick changes are not all said, but the last one always is. A busy PC takes longer, and may then hear one more every three seconds.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i <= 50; i++)
            {
                text.Text = $"Read {i} of 50";
                await Task.Delay(5);
            }

            await Ui.Until(() => heard.Contains("Read 50 of 50"));
            Assert.InRange(heard.Count(h => h.StartsWith("Read", StringComparison.Ordinal)), 1, 3 + (int)(clock.Elapsed.TotalSeconds / 3));

            // The same message counts again after it was gone.
            text.Visibility = Visibility.Collapsed;
            await Idle();
            text.Visibility = Visibility.Visible;
            await Ui.Until(() => heard.Count(h => h == "Read 50 of 50") == 2);
        }
        finally
        {
            await Task.Run(() => Automation.RemoveAutomationEventHandler(AutomationElementIdentifiers.LiveRegionChangedEvent, seen, listener));
            window.Close();
        }
    });

    [Fact]
    public Task Text_below_the_edge_can_be_reached_from_the_keyboard() => Ui.Run(async () =>
    {
        var text = new Border { Height = 2000 };
        var area = new ScrollViewer { Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = text };
        Window window = Offscreen(area);
        window.Show();
        try
        {
            await Idle();
            Assert.True(area.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)) || area.Focus());
            Assert.Same(area, Keyboard.FocusedElement);
            area.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.PageDown) { RoutedEvent = Keyboard.KeyDownEvent });
            await Idle();
            Assert.True(area.VerticalOffset > 0);

            // Without anything to scroll it is not a stop on the way.
            text.Height = 10;
            await Idle();
            Assert.False(area.Focusable);
        }
        finally
        {
            window.Close();
        }
    });

    [Theory]
    [InlineData(1366, 728, 1280, 728)]
    [InlineData(683, 344, 683, 344)]
    [InlineData(1920, 1040, 1280, 820)]
    public Task The_window_fits_on_the_screen(double width, double height, double expectedWidth, double expectedHeight) => Ui.Run(() =>
    {
        var window = new MainWindow { MinWidth = 820, MinHeight = 560, Width = 1280, Height = 820 };
        window.FitTo(new Size(width, height));
        Assert.Equal((expectedWidth, expectedHeight), (window.Width, window.Height));
        Assert.True(window.MinWidth <= width && window.MinHeight <= height);
        window.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task Signing_out_stops_a_running_change_at_a_safe_point() => Ui.WithDemo(async (shell, _) =>
    {
        Assert.False(shell.StopRunningChange());
        await shell.Storage.StartScanAsync(@"C:\");
        shell.Storage.Tab = StorageTab.Cleanup;
        await Ui.Until(() => shell.Storage.CleanupRows.Any(r => r.CanRecycle));
        shell.Storage.CleanupRows.First(r => r.CanRecycle).IsSelected = true;
        await shell.Storage.ReviewCleanupAsync();
        PlanDialogViewModel dialog = shell.Dialog!;
        Assert.False(shell.StopRunningChange()); // Nothing has changed yet, so nothing holds Windows up.
        Task run = dialog.ConfirmAsync();
        Assert.Equal(PlanPhase.Running, dialog.Phase);
        Assert.True(shell.StopRunningChange());
        await run;
        Assert.Equal(PlanPhase.Done, dialog.Phase);
        Assert.Contains("Stopped", dialog.Summary);
        Assert.False(shell.StopRunningChange());
    });
}
