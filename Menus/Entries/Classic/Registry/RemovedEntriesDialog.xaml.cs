using System;
using System.Collections.Generic;
using System.Security;
using System.Windows;
using System.Windows.Controls;

namespace ShellEd
{
    /// <summary>Muestra las entradas quitadas y permite recuperarlas.</summary>
    public partial class RemovedEntriesDialog : Window
    {
        public RemovedEntriesDialog()
        {
            InitializeComponent();
            RefreshList();
        }

        public bool HasRestoredEntries { get; private set; }

        private void RefreshList()
        {
            IList<RemovedMenuEntry> entries = RemovedEntryStore.Load();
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
                RemovedEntryStore.Restore(entry);
                HasRestoredEntries = true;
                RefreshList();
            }
            catch (Exception error) when (entry.IsMachine && error is UnauthorizedAccessException or SecurityException)
            {
                MessageBox.Show(this, "Esta entrada se quitó para todo el equipo. Abre ShellEd como administrador para recuperarla.",
                    "Entradas quitadas", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception error)
            {
                MessageBox.Show(this, "No se pudo recuperar la entrada.\n\n" + error.Message,
                    "Entradas quitadas", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
