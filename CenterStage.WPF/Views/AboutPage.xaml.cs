using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;
using CenterStage.WPF.Services;

namespace CenterStage.WPF.Views
{
    /// <summary>
    /// About page displaying application information
    /// </summary>
    public partial class AboutPage : System.Windows.Controls.UserControl
    {
        public string DisplayVersion => "Version " + typeof(AboutPage).Assembly.GetName().Version!.ToString(3);

        private void OpenGitHub(object sender, RequestNavigateEventArgs e)
        {
            e.Handled = true;
            if (e.Uri != AppBranding.GitHubUri) return;
            try
            {
                Process.Start(new ProcessStartInfo(AppBranding.GitHubProfile) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or System.IO.IOException)
            {
                AppDialog.Error(Window.GetWindow(this), "Could not open GitHub",
                    "Open this link in your browser instead.", AppBranding.GitHubProfile);
            }
        }

        public AboutPage()
        {
            InitializeComponent();
        }
    }
}
