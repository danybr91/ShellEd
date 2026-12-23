using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ShellEd
{
    public partial class ModernHandlersDialog : Window
    {
        private readonly MenuEditorMode mode;
        private readonly bool desktop;
        private readonly string extension;
        private readonly Task<(IList<ModernMenuEntry> Entries, int Unreadable)> catalog;
        private readonly ExtensionMenuEntry.Session session;
        private IList<ModernMenuEntry> entries = new List<ModernMenuEntry>();
        private IList<ExtensionMenuEntry> handlers = new List<ExtensionMenuEntry>();
        private int unreadable;
        private bool loaded;

        internal ModernHandlersDialog(MenuEditorMode mode, bool desktop, string extension,
            Task<(IList<ModernMenuEntry> Entries, int Unreadable)> catalog, ExtensionMenuEntry.Session session)
        {
            this.session = session;
            this.mode = mode;
            this.desktop = desktop;
            this.extension = extension;
            this.catalog = catalog;
            InitializeComponent();
        }

        internal IList<ExtensionMenuEntry> Handlers => handlers;

        private void Accept_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            Status.Text = "Consultando paquetes instalados…";
            try
            {
                var result = await catalog;
                entries = result.Entries;
                unreadable = result.Unreadable;
                handlers = session.LoadModern(entries);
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
            var matching = entries.Where(entry => CurrentScope.IsChecked != true || entry.Matches(mode, desktop, extension))
                .Select(entry => entry.ClassId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var visible = handlers.Where(handler => matching.Contains(handler.ClassId)).ToList();
            Registrations.ItemsSource = visible;
            Status.Text = $"{visible.Count} {(visible.Count == 1 ? "extensión" : "extensiones")}. Los cambios se aplicarán al pulsar «Guardar todos» en la ventana principal." +
                (unreadable > 0 ? $" No se pudieron leer {unreadable} manifiestos." : string.Empty);
        }

        private async void Customize_Click(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            button.IsEnabled = false;
            try
            {
                await WindowsSettings.OpenAsync("ms-settings:personalization-contextmenu");
            }
            catch (Win32Exception error)
            {
                MessageDialog.Show(this, "No se pudo abrir la personalización del menú contextual. " + error.Message,
                    "Menú contextual moderno", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                button.IsEnabled = true;
            }
        }
    }
}
