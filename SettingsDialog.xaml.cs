using System.Windows;

namespace ShellEd
{
    public partial class SettingsDialog : Window
    {
        public SettingsDialog(bool showPreviewIcons)
        {
            InitializeComponent();
            ShowPreviewIconsCheckBox.IsChecked = showPreviewIcons;
        }

        public bool ShowPreviewIcons
        {
            get { return ShowPreviewIconsCheckBox.IsChecked == true; }
        }

        private void Accept_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }
    }
}
