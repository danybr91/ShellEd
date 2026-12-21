using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace ShellEd
{
    public partial class ModernHandlersDialog : Window
    {
        private readonly MenuEditorMode mode;
        private readonly bool desktop;
        private readonly string extension;
        private readonly Task<(IList<ModernMenuEntry> Entries, int Unreadable)> catalog;
        private IList<ModernMenuEntry> entries = new List<ModernMenuEntry>();
        private int unreadable;
        private bool loaded;

        internal ModernHandlersDialog(MenuEditorMode mode, bool desktop, string extension,
            Task<(IList<ModernMenuEntry> Entries, int Unreadable)> catalog)
        {
            this.mode = mode;
            this.desktop = desktop;
            this.extension = extension;
            this.catalog = catalog;
            InitializeComponent();
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            Status.Text = "Consultando paquetes instalados…";
            try
            {
                var result = await catalog;
                entries = result.Entries;
                unreadable = result.Unreadable;
                loaded = true;
                RefreshList();
            }
            catch (Exception error)
            {
                Status.Text = "No se pudieron consultar las extensiones modernas. " + error.Message;
            }
        }

        private void Scope_Changed(object sender, RoutedEventArgs e)
        {
            if (loaded) RefreshList();
        }

        private void RefreshList()
        {
            var visible = entries.Where(entry => CurrentScope.IsChecked != true || entry.Matches(mode, desktop, extension)).ToList();
            Registrations.ItemsSource = visible;
            Status.Text = $"{visible.Count} registros. Windows decide el orden y la visibilidad efectiva. " +
                "La personalización nativa depende de la versión de Windows." +
                (unreadable > 0 ? $" No se pudieron leer {unreadable} manifiestos." : string.Empty);
        }

        private void Customize_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:personalization-contextmenu") { UseShellExecute = true });
            }
            catch (Win32Exception error)
            {
                MessageBox.Show(this, "No se pudo abrir la personalización del menú contextual. " + error.Message,
                    "Menú contextual moderno", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
