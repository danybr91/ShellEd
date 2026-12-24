using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ShellEd
{
    /// <summary>Muestra las entradas quitadas, para recuperar una en su menú o en el que está abierto, o eliminar sus copias.</summary>
    public partial class RemovedEntriesDialog : Window
    {
        private readonly string currentMenu;
        private readonly ModernMenuService modernMenu;
        private readonly Func<RemovedMenuEntry, string> getBlock;
        private readonly Func<RemovedMenuEntry, string> getDeletionBlock;
        private readonly Func<Window, IReadOnlyList<RemovedMenuEntry>, bool> delete;

        /// <param name="modernMenu">Menú moderno, o null si esta versión de Windows no lo tiene.</param>
        /// <param name="currentMenu">Descripción del menú que está abierto.</param>
        /// <param name="getBlock">Devuelve por qué el menú abierto no admite una entrada, o null.</param>
        /// <param name="getDeletionBlock">Devuelve por qué no se puede eliminar una copia, o null.</param>
        /// <param name="delete">Pide confirmación y elimina las copias elegidas. Devuelve si ha podido cambiar algo.</param>
        internal RemovedEntriesDialog(ModernMenuService modernMenu, string currentMenu, Func<RemovedMenuEntry, string> getBlock,
            Func<RemovedMenuEntry, string> getDeletionBlock, Func<Window, IReadOnlyList<RemovedMenuEntry>, bool> delete)
        {
            this.modernMenu = modernMenu;
            this.getDeletionBlock = getDeletionBlock;
            this.delete = delete;
            this.currentMenu = currentMenu;
            this.getBlock = getBlock;
            InitializeComponent();
            Reload();
        }

        private void Reload()
        {
            IList<RemovedMenuEntry> entries = RemovedEntryStore.Load()
                .Concat(modernMenu?.LoadRemoved() ?? Enumerable.Empty<RemovedMenuEntry>())
                .OrderByDescending(entry => entry.RemovedAt).ToList();
            Entries.ItemsSource = entries;
            EmptyMessage.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateMessage();
        }

        /// <summary>Entrada elegida para devolverla al menú.</summary>
        public RemovedMenuEntry SelectedEntry => Entries.SelectedItems.Count == 1 ? (RemovedMenuEntry)Entries.SelectedItem : null;

        /// <summary>Se recupera en el menú que está abierto, y no en el suyo.</summary>
        public bool UsesCurrentMenu { get; private set; }

        private void Entries_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateMessage();

        private void UpdateMessage()
        {
            List<RemovedMenuEntry> selected = Entries.SelectedItems.Cast<RemovedMenuEntry>().ToList();
            bool isDamaged = SelectedEntry?.IsDamaged == true;
            string block = SelectedEntry == null || isDamaged ? null : getBlock(SelectedEntry);
            RestoreButton.IsEnabled = SelectedEntry != null && !isDamaged;
            RestoreHereButton.IsEnabled = SelectedEntry != null && !isDamaged && block == null;
            RemovedMenuEntry kept = selected.FirstOrDefault(entry => getDeletionBlock(entry) != null);
            DeleteButton.IsEnabled = selected.Count > 0 && kept == null;
            Message.Text = (selected.Count > 1 ? $"{selected.Count} entradas elegidas. Para recuperar, elige solo una."
                : isDamaged ? "Esta copia no se puede leer, así que no se puede recuperar."
                : "Menú actual: " + currentMenu + "." + (block == null ? null : "\nNo se puede recuperar en él: " + block))
                + (kept == null ? null : "\nNo se puede eliminar «" + kept.Name + "»: " + getDeletionBlock(kept));
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (delete(this, Entries.SelectedItems.Cast<RemovedMenuEntry>().ToList())) Reload();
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
