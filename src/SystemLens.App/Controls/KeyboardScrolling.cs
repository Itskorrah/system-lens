using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace SystemLens.App.Controls;

/// <summary>
/// Lets the keyboard reach text that lies below the edge. A scroll area that has more to show takes the focus, and then the
/// arrow and page keys move it. The scroll areas inside tables, lists and boxes already follow what is selected in them.
/// </summary>
internal static class KeyboardScrolling
{
    public static void Register() => EventManager.RegisterClassHandler(typeof(ScrollViewer), ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((sender, e) =>
    {
        if (sender is ScrollViewer { TemplatedParent: null } area && e.OriginalSource == area)
        {
            bool hasMore = area.ScrollableHeight > 0;
            if (area.Focusable != hasMore)
            {
                area.SetCurrentValue(UIElement.FocusableProperty, hasMore);
                area.SetResourceReference(FrameworkElement.FocusVisualStyleProperty, "FocusRing");
            }

            if (AutomationProperties.GetName(area).Length == 0)
            {
                AutomationProperties.SetName(area, "Page content");
            }
        }
    }));
}
