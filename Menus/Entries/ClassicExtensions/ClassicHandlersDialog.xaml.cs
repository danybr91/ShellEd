using System.Collections.Generic;
using System.Windows;

namespace ShellEd
{
    public partial class ClassicHandlersDialog : Window
    {
        internal ClassicHandlersDialog(IList<ClassicExtensionMenuEntry> handlers)
        {
            InitializeComponent();
            Heading.Text = "Extensiones clásicas de este usuario";
            Registrations.ItemsSource = handlers;
            EmptyMessage.Visibility = handlers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Accept_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }
    }
}
