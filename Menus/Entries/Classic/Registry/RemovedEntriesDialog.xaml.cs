using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ShellEd
{
    /// <summary>Muestra las entradas quitadas y permite elegir una para recuperarla.</summary>
    public partial class RemovedEntriesDialog : Window
    {
        /// <param name="modernMenu">Menú moderno, o null si esta versión de Windows no lo tiene.</param>
        internal RemovedEntriesDialog(ModernMenuService modernMenu)
        {
            InitializeComponent();
            IList<RemovedMenuEntry> entries = RemovedEntryStore.Load()
                .Concat(modernMenu?.LoadRemoved() ?? Enumerable.Empty<RemovedMenuEntry>())
                .OrderByDescending(entry => entry.RemovedAt).ToList();
            Entries.ItemsSource = entries;
            EmptyMessage.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Entrada elegida para devolverla al menú.</summary>
        public RemovedMenuEntry SelectedEntry => Entries.SelectedItem as RemovedMenuEntry;

        private void Entries_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            RestoreButton.IsEnabled = SelectedEntry != null;
        }

        private void Restore_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedEntry.IsMachine && !WindowsPrivileges.IsAdministrator())
            {
                MessageDialog.Show(this, "Esta entrada se quitó para todo el equipo. Abre ShellEd como administrador para recuperarla.",
                    "Entradas quitadas", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            DialogResult = true;
        }
    }
}