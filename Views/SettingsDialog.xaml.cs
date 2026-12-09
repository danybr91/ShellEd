using System.Windows;

namespace ShellEd
{
    /// <summary>Permite modificar las opciones generales de ShellEd.</summary>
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
