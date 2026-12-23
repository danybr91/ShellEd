using System;
using System.Collections.Generic;
using System.Linq;
using System.Security;
using System.Windows;
using System.Windows.Controls;

namespace ShellEd
{
    /// <summary>Muestra las entradas quitadas y permite recuperarlas.</summary>
    public partial class RemovedEntriesDialog : Window
    {
        private readonly ModernMenuService modernMenu;

        /// <param name="modernMenu">Menú moderno, o null si esta versión de Windows no lo tiene.</param>
        internal RemovedEntriesDialog(ModernMenuService modernMenu)
        {
            this.modernMenu = modernMenu;
            InitializeComponent();
            RefreshList();
        }

        public bool HasRestoredEntries { get; private set; }

        private void RefreshList()
        {
            IList<RemovedMenuEntry> entries = RemovedEntryStore.Load()
                .Concat(modernMenu?.LoadRemoved() ?? Enumerable.Empty<RemovedMenuEntry>())
                .OrderByDescending(entry => entry.RemovedAt).ToList();
            Entries.ItemsSource = entries;
            EmptyMessage.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Entries_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            RestoreButton.IsEnabled = Entries.SelectedItem != null;
        }

        private void Restore_Click(object sender, RoutedEventArgs e)
        {
            if (Entries.SelectedItem is not RemovedMenuEntry entry)
            {
                return;
            }

            try
            {
                if (entry.IsModern)
                {
                    if (modernMenu.NeedsSlot(entry) && !ModernCertificateDialog.Ensure(this, modernMenu)) return;
                    ProgressDialog.Run(this, "Recuperando la entrada…", () => modernMenu.Restore(entry));
                }
                else
                {
                    RemovedEntryStore.Restore(entry);
                }
                HasRestoredEntries = true;
                RefreshList();
            }
            catch (Exception error) when (entry.IsMachine && error is UnauthorizedAccessException or SecurityException)
            {
                MessageDialog.Show(this, "Esta entrada se quitó para todo el equipo. Abre ShellEd como administrador para recuperarla.",
                    "Entradas quitadas", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception error)
            {
                MessageDialog.Show(this, "No se pudo recuperar la entrada.\n\n" + error.Message,
                    "Entradas quitadas", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
