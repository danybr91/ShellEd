using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ShellEd
{
    /// <summary>Muestra las entradas quitadas y permite elegir una para recuperarla en su menú o en el que está abierto.</summary>
    public partial class RemovedEntriesDialog : Window
    {
        private readonly string currentMenu;
        private readonly Func<RemovedMenuEntry, string> getBlock;

        /// <param name="modernMenu">Menú moderno, o null si esta versión de Windows no lo tiene.</param>
        /// <param name="currentMenu">Descripción del menú que está abierto.</param>
        /// <param name="getBlock">Devuelve por qué el menú abierto no admite una entrada, o null.</param>
        internal RemovedEntriesDialog(ModernMenuService modernMenu, string currentMenu, Func<RemovedMenuEntry, string> getBlock)
        {
            this.currentMenu = currentMenu;
            this.getBlock = getBlock;
            InitializeComponent();
            IList<RemovedMenuEntry> entries = RemovedEntryStore.Load()
                .Concat(modernMenu?.LoadRemoved() ?? Enumerable.Empty<RemovedMenuEntry>())
                .OrderByDescending(entry => entry.RemovedAt).ToList();
            Entries.ItemsSource = entries;
            EmptyMessage.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateMessage();
        }

        /// <summary>Entrada elegida para devolverla al menú.</summary>
        public RemovedMenuEntry SelectedEntry => Entries.SelectedItem as RemovedMenuEntry;

        /// <summary>Se recupera en el menú que está abierto, y no en el suyo.</summary>
        public bool UsesCurrentMenu { get; private set; }

        private void Entries_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateMessage();

        private void UpdateMessage()
        {
            string block = SelectedEntry == null ? null : getBlock(SelectedEntry);
            RestoreButton.IsEnabled = SelectedEntry != null;
            RestoreHereButton.IsEnabled = SelectedEntry != null && block == null;
            Message.Text = "Menú actual: " + currentMenu + "." + (block == null ? null : "\nNo se puede recuperar en él: " + block);
        }

        private void RestoreHere_Click(object sender, RoutedEventArgs e)
        {
            UsesCurrentMenu = true;
            DialogResult = true;
        }

        private void Restore_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedEntry.IsMachine && !WindowsPrivileges.IsAdministrator())
            {
                MessageDialog.Show(this, "Esta entrada se quitó para todo el equipo. Abre ShellEd como administrador para recuperarla en su menú original.",
                    "Entradas quitadas", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            DialogResult = true;
        }
    }
}
