using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;

namespace LaunchDeck.Companion.Editor;

/// <summary>
/// Text that screen readers announce when it changes. WPF only marks an element with
/// <see cref="AutomationProperties.LiveSettingProperty"/>; the change itself has to be raised.
/// </summary>
public static class LiveRegion
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(LiveRegion), new PropertyMetadata("", OnTextChanged));

    public static string GetText(TextBlock element) => (string)element.GetValue(TextProperty);

    public static void SetText(TextBlock element, string value) => element.SetValue(TextProperty, value);

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var element = (TextBlock)d;
        element.Text = (string?)e.NewValue ?? "";
        AutomationProperties.SetLiveSetting(element, AutomationLiveSetting.Polite);
        if (element.Text.Length == 0 || !AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) return;
        // The text can still be hidden here, because it appears together with its first content.
        element.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            UIElementAutomationPeer.CreatePeerForElement(element)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
    }
}
