namespace CenterStage.WPF.Views;

/// <summary>Bounded native WPF bars; standard list navigation and automation expose every bucket.</summary>
public partial class ActivityTimeline : System.Windows.Controls.UserControl
{
    public ActivityTimeline()
    {
        InitializeComponent();
        ActivityBars.ItemContainerGenerator.StatusChanged += (_, _) =>
        {
            if (ActivityBars.ItemContainerGenerator.Status == System.Windows.Controls.Primitives.GeneratorStatus.ContainersGenerated &&
                ActivityBars.SelectedIndex < 0 && DataContext is ViewModels.StatisticsViewModel model &&
                model.CurrentBucket >= 0 && model.CurrentBucket < ActivityBars.Items.Count)
                ActivityBars.SelectedIndex = model.CurrentBucket;
        };
    }

    private void Bucket_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not System.Windows.Controls.ListBoxItem item) return;
        // Keep arrow navigation on the displayed hour without pulling focus from other controls.
        if (ActivityBars.IsKeyboardFocusWithin) item.Focus();
        item.IsSelected = true;
    }
}
