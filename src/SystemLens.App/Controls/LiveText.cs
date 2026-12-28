using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SystemLens.App.Controls;

/// <summary>
/// Text that a screen reader says by itself when it changes or appears. WPF only stores AutomationProperties.LiveSetting and
/// tells nobody about a change, so a plain TextBlock stays silent. Quick changes, such as a count, are said once in a while.
/// </summary>
public sealed class LiveText : TextBlock
{
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan BetweenTwo = TimeSpan.FromSeconds(3);
    private readonly DispatcherTimer _timer;
    private string _said = "";
    private long _saidAt;

    static LiveText() => TextProperty.OverrideMetadata(typeof(LiveText), new FrameworkPropertyMetadata((text, _) => ((LiveText)text).Plan()));

    public LiveText()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = Settle };
        _timer.Tick += (_, _) => Say();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                _said = ""; // The same text counts as news when it comes back.
            }

            Plan();
        };
    }

    private void Plan()
    {
        if (!_timer.IsEnabled && IsVisible && Text.Length > 0 && Text != _said)
        {
            TimeSpan left = _saidAt == 0 ? TimeSpan.Zero : BetweenTwo - System.Diagnostics.Stopwatch.GetElapsedTime(_saidAt);
            _timer.Interval = left > Settle ? left : Settle;
            _timer.Start();
        }
    }

    private void Say()
    {
        _timer.Stop();
        if (IsVisible && Text.Length > 0 && Text != _said)
        {
            (_said, _saidAt) = (Text, System.Diagnostics.Stopwatch.GetTimestamp());
            if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            {
                UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
        }
    }
}
