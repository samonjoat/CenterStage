using CenterStage.Core.Services;

namespace CenterStage.WPF.Views;

public partial class DiagnosticsPage : System.Windows.Controls.UserControl
{
    public DiagnosticsPage() : this(null) { }
    internal DiagnosticsPage(IDebugFileLogger? logger)
    {
        InitializeComponent();
        LogsHost.Content = new DebugLogsPage(logger, null);
        StatisticsHost.Content = new StatisticsPage();
        OptionsHost.Content = new DiagnosticsOptionsPage(logger);
    }
}
