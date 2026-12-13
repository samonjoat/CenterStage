using System.Windows;
using System.Windows.Input;
using WindowsMessage = System.Windows.MessageBox;

namespace CenterStage.WPF.Views;

internal partial class AppDialog : Window
{
    internal AppDialog(string title, string message, string? action = null, string? detail = null)
    {
        InitializeComponent();
        Heading.Text = Title = title;
        Body.Text = message;
        Detail.Text = detail;
        if (string.IsNullOrEmpty(detail)) Detail.Visibility = Visibility.Collapsed;
        PrimaryAction.Content = action ?? "OK";
        if (action == null) CancelAction.Visibility = Visibility.Collapsed;
        ContentRendered += (_, _) => (action == null ? PrimaryAction : CancelAction).Focus();
    }

    internal static bool Confirm(Window owner, string title, string message, string action) =>
        new AppDialog(title, message, action, "This cannot be undone.").Present(owner);

    internal static void Error(Window? owner, string title, string message, string? detail = null)
    {
        try
        {
            new AppDialog(title, message, detail: detail).Present(owner);
        }
        catch (Exception ex)
        {
            // During startup or shutdown even the resource dictionaries or dispatcher may be unavailable.
            System.Diagnostics.Debug.WriteLine(ex);
            WindowsMessage.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    internal bool Present(Window? owner)
    {
        var previous = Keyboard.FocusedElement;
        if (owner is { IsVisible: true, IsEnabled: true } && owner.WindowState != WindowState.Minimized)
        {
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        var host = Owner as MainWindow;
        if (host != null) host.DialogShade.Visibility = Visibility.Visible;
        try { return ShowDialog() == true; }
        finally
        {
            if (host != null) host.DialogShade.Visibility = Visibility.Collapsed;
            if (Owner is { IsActive: true } && previous is UIElement { IsVisible: true, IsEnabled: true } element &&
                GetWindow(element) == Owner) element.Focus();
        }
    }

    protected override void OnKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; Close(); return; }
        base.OnKeyDown(e);
    }

    private void Dismiss(object sender, RoutedEventArgs e) => Close();
    private void Accept(object sender, RoutedEventArgs e) => DialogResult = true;
}
