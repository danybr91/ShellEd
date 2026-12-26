using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace ShellEd
{
    /// <summary>Muestra lo creado con ShellEd en todos los menús, para encontrarlo o quitarlo.</summary>
    public partial class AddedEntriesDialog : Window
    {
        internal const string OwnGroup = "Creado con ShellEd";
        internal const string DoubtfulGroup = "Quizá creado con ShellEd: tiene un nombre como los suyos, pero no su marca";

        private readonly Func<IList<AddedEntry>> load;
        private readonly Func<Window, IReadOnlyList<AddedEntry>, bool> remove;
        private readonly bool isAdministrator;
        private ICollectionView view;

        /// <param name="load">Lee las entradas.</param>
        /// <param name="remove">Pide confirmación y quita las elegidas. Devuelve si ha podido cambiar algo.</param>
        internal AddedEntriesDialog(Func<IList<AddedEntry>> load, Func<Window, IReadOnlyList<AddedEntry>, bool> remove, bool isAdministrator)
        {
            this.load = load;
            this.remove = remove;
            this.isAdministrator = isAdministrator;
            InitializeComponent();
            Reload();
        }

        /// <summary>Entrada a la que se ha elegido ir.</summary>
        internal AddedEntry Target { get; private set; }

        private IReadOnlyList<AddedEntry> SelectedEntries => Entries.SelectedItems.Cast<AddedEntry>().ToList();

        private void Reload()
        {
            // Se conserva el orden que se haya elegido en las columnas.
            List<SortDescription> order = view?.SortDescriptions.ToList() ?? new() { new SortDescription(nameof(AddedEntry.Created), ListSortDirection.Descending) };
            IList<AddedEntry> entries = load();
            view = new ListCollectionView(entries.ToList()) { Filter = Matches };
            foreach (SortDescription item in order) view.SortDescriptions.Add(item);
            if (entries.Any(entry => entry.State == AddedEntryState.Doubtful))
            {
                var groups = new PropertyGroupDescription(nameof(AddedEntry.Group));
                groups.GroupNames.Add(OwnGroup);
                groups.GroupNames.Add(DoubtfulGroup);
                view.GroupDescriptions.Add(groups);
            }
            Entries.ItemsSource = view;
            Entries.SelectedItem = null;
            Update();
        }

        private bool Matches(object item)
        {
            var entry = (AddedEntry)item;
            string text = string.Join(" ", entry.Name, entry.Content, entry.MenuType, entry.Place, entry.Extensions, entry.StateText);
            return Search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => text.Contains(word, StringComparison.CurrentCultureIgnoreCase));
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            view.Refresh();
            Update();
        }

        private void Entries_SelectionChanged(object sender, SelectionChangedEventArgs e) => Update();

        private void Update()
        {
            EmptyMessage.Text = Search.Text.Length > 0 ? "No hay nada que coincida con la búsqueda." : "Todavía no hay nada creado con ShellEd.";
            EmptyMessage.Visibility = view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
            IReadOnlyList<AddedEntry> selected = SelectedEntries;
            string block = GetRemovalBlock(selected);
            RemoveButton.IsEnabled = selected.Count > 0 && block == null;
            GoButton.IsEnabled = selected.Count == 1 && selected[0].State is AddedEntryState.Present or AddedEntryState.NoPackage or AddedEntryState.Doubtful;
            Message.Text = selected.Count == 0 ? "Elige una entrada, o varias con Ctrl o Mayús."
                : block ?? (selected.Count > 1 ? $"{selected.Count} entradas elegidas." : Explain(selected[0]));
        }

        private string GetRemovalBlock(IReadOnlyList<AddedEntry> entries)
        {
            if (entries.Any(entry => entry.State == AddedEntryState.Damaged)) return "Los datos de esta entrada no se pueden leer. Puedes desinstalarla en Configuración de Windows › Aplicaciones, con el nombre que ves aquí.";
            if (entries.Count > 1 && entries.Any(entry => entry.State == AddedEntryState.Doubtful)) return "Lo que quizá no sea de ShellEd solo se puede quitar de uno en uno.";
            return entries.Any(entry => entry.IsMachine) && !isAdministrator ? "Se creó para todo el equipo. Abre ShellEd como administrador para quitarlo." : null;
        }

        private static string Explain(AddedEntry entry) => entry.State switch
        {
            AddedEntryState.Missing => "Se ha borrado sin ShellEd. «Quitar» solo la borra de esta lista.",
            AddedEntryState.NoPackage => "Se ha desinstalado desde Windows y ya no sale en el menú, aunque ShellEd conserva sus datos.",
            AddedEntryState.Doubtful => "ShellEd no puede confirmar que la creara. Ve a la entrada y compruébala antes de quitarla.",
            _ => entry.Content
        };

        private void Remove_Click(object sender, RoutedEventArgs e)
        {
            if (remove(this, SelectedEntries)) Reload();
        }

        private void Go_Click(object sender, RoutedEventArgs e)
        {
            Target = SelectedEntries[0];
            DialogResult = true;
        }
    }
}
