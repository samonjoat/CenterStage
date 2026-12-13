namespace CenterStage.WPF.Views;

/// <summary>Bounded native WPF bars; standard list navigation and automation expose every bucket.</summary>
public partial class ActivityTimeline : System.Windows.Controls.UserControl
{
    public ActivityTimeline() => InitializeComponent();

    private void Bucket_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!ActivityBars.IsKeyboardFocusWithin && sender is System.Windows.Controls.ListBoxItem item)
            item.IsSelected = true;
    }
}
