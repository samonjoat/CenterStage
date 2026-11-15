namespace CenterStage.WPF.Views
{
    /// <summary>
    /// About page displaying application information
    /// </summary>
    public partial class AboutPage : System.Windows.Controls.UserControl
    {
        public string DisplayVersion => "Version " + typeof(AboutPage).Assembly.GetName().Version!.ToString(3);

        public AboutPage()
        {
            InitializeComponent();
        }
    }
}
