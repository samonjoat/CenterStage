using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace CenterStage.WPF.Helpers;

/// <summary>Announces loaded status changes to existing automation clients and releases listeners on unload.</summary>
public static class StatusAnnouncement
{
    private static readonly ConditionalWeakTable<TextBlock, Lifetime> Lifetimes = new();
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached("Enabled", typeof(bool),
        typeof(StatusAnnouncement), new PropertyMetadata(false, Changed));
    public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);
    internal static bool IsListening(TextBlock text) => Lifetimes.TryGetValue(text, out var lifetime) && lifetime.Listening;
    private static void Changed(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is TextBlock text) Lifetimes.GetValue(text, element => new Lifetime(element)).SetEnabled((bool)e.NewValue);
    }
    private sealed class Lifetime
    {
        private static readonly DependencyPropertyDescriptor Text = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
        private readonly TextBlock _element;
        private bool _enabled, _listening;
        public bool Listening => _listening;
        public Lifetime(TextBlock element)
        {
            _element = element;
            element.Loaded += (_, _) => Update();
            element.Unloaded += (_, _) => Stop();
        }
        public void SetEnabled(bool enabled)
        {
            _enabled = enabled;
            AutomationProperties.SetLiveSetting(_element, enabled ? AutomationLiveSetting.Polite : AutomationLiveSetting.Off);
            Update();
        }
        private void Update()
        {
            if (!_enabled || !_element.IsLoaded) { Stop(); return; }
            if (_listening) return;
            Text.AddValueChanged(_element, TextChanged); _listening = true;
        }
        private void Stop()
        {
            if (!_listening) return;
            Text.RemoveValueChanged(_element, TextChanged); _listening = false;
        }
        private void TextChanged(object? sender, EventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(_element.Text))
                FrameworkElementAutomationPeer.FromElement(_element)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}
