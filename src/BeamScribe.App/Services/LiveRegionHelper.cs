using System.Windows;
using System.Windows.Automation.Peers;

namespace BeamScribe.App.Services;

internal static class LiveRegionHelper
{
    public static void Announce(FrameworkElement? element)
    {
        if (element is null)
        {
            return;
        }

        element.UpdateLayout();
        var peer = UIElementAutomationPeer.CreatePeerForElement(element);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
