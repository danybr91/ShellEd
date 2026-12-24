using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;

namespace ShellEd
{
    /// <summary>Devuelve al menú las entradas que se quitaron.</summary>
    public partial class MainWindow
    {
        private void OpenLevel(MenuEntry menu)
        {
            if (ReferenceEquals(OpenMenu, menu)) return;
            CloseSubmenu();
            if (menu == null) return;
            if (menu.IsExtended) SetExtendedPreview(true);
            SelectedEntry = menu;
            OpenSubmenu();
        }

        private void InsertIntoLevel(MenuEntry entry)
        {
            // Una entrada de archivos y carpetas está en los dos menús.
            var targets = IsModernMenu || navigationPath.Count > 0 || entry.IsExtended ? new[] { GetEditableEntries(entry) }.ToList()
                : GetEntryModes(entry, extendedBaseMode).Select(mode => entriesByMode[mode]).ToList();
            foreach (ObservableCollection<MenuEntry> entries in targets) entries.Add(entry);
        }

        private void RemovedEntries_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dialog = new RemovedEntriesDialog(SupportsModernMenu ? modernMenu : null) { Owner = this };
                if (dialog.ShowDialog() == true && !RecoverEntry(dialog.SelectedEntry))
                {
                    MessageDialog.Show(this, StatusText, "Entradas quitadas", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception error)
            {
                MessageDialog.Show(this, "No se pudieron consultar las entradas quitadas.\n\n" + error.Message,
                    "Entradas quitadas", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>Devuelve al menú una entrada quitada, sin guardar. Devuelve falso si no se puede, con el motivo en el estado.</summary>
        private bool RecoverEntry(RemovedMenuEntry removed)
        {
            try
            {
                FindRemovedEntries();
                // Si se quitó desde que se abrió ShellEd, es la misma entrada que usa el historial.
                MenuEntry entry = knownEntries.Keys.FirstOrDefault(item => removed.Id
                    == (item is OwnModernMenuEntry modern ? modern.RemovedCopy : RegistryMenuEntry.GetRemovedCopy(item)));
                if (entry != null && (removed.IsModern ? modernEntries : entriesByMode.Values.SelectMany(entries => entries))
                    .Any(root => ReferenceEquals(root, entry) || root.Children.Contains(entry)))
                {
                    StatusText = "«" + removed.Name + "» ya está en el menú, sin guardar.";
                    return false;
                }
                return removed.IsModern ? RecoverModernEntry(removed, entry as OwnModernMenuEntry) : RecoverClassicEntry(removed, entry);
            }
            catch (Exception error)
            {
                StatusText = "No se pudo recuperar «" + removed.Name + "»: " + error.Message;
                return false;
            }
        }

        private bool RecoverModernEntry(RemovedMenuEntry removed, OwnModernMenuEntry entry)
        {
            ModernMenuNode node = modernMenu.ReadRemoved(removed.Id);
            MenuEntry menu = node.Menu == null ? null : modernEntries.FirstOrDefault(item => item.IsMenu && item.Name == node.Menu
                && ModernMenuScope.Describe(((OwnModernMenuEntry)item).Scope) == ModernMenuScope.Describe(node));
            var destination = ModernMenuScope.Matches(node, extendedBaseMode, isDesktopContext, GetModernPreviewExtension()) && IsModernMenu
                ? CurrentDestination : ModernMenuScope.GetDestination(node);
            if (!GoToMenu(destination)) return false;
            if (menu == null && (!EnsureModernSlot() || !EnsureModernCertificate())) return false;

            if (entry == null)
            {
                entry = OwnModernMenuEntry.FromNode(node);
                entry.RemovedCopy = removed.Id;
                entry.SetDefaultPlacement();
            }
            // Si su menú ya no existe, vuelve al primer nivel de los mismos sitios.
            entry.Scope.Places = menu == null ? node.Places?.ToList() : null;
            entry.Scope.Extensions = menu == null ? node.Extensions?.ToList() : null;
            ReturnToMenu(entry, menu);
            return true;
        }

        private bool RecoverClassicEntry(RemovedMenuEntry removed, MenuEntry entry)
        {
            string parent = RegistryMenuEntry.GetParentIdentity(removed.Path);
            string scope = parent == null ? removed.Path.Substring(0, removed.Path.LastIndexOf('\\')) : RegistryMenuEntry.GetRootScope(removed.Path);
            var destination = IsClassicMenu && IsShownIn(scope, extendedBaseMode, specificScope) ? CurrentDestination : RegistryMenuEntry.GetDestination(scope);
            if (!GoToMenu(destination)) return false;

            MenuEntry menu = parent == null ? null : FindByIdentity(RootEntries, parent);
            if (parent != null && menu == null) throw new InvalidOperationException("Estaba dentro de un menú que ya no existe. Recupera antes ese menú.");
            ReturnToMenu(entry ?? RegistryMenuEntry.ReadRemoved(removed), menu);
            return true;
        }

        private void ReturnToMenu(MenuEntry entry, MenuEntry menu)
        {
            OpenLevel(menu);
            InsertNewEntry(entry, Describe(entry) + " recuperado", () => InsertIntoLevel(entry));
            LoadModernIcons(entry);
            StatusText = "«" + entry.Name + "» vuelve al menú en la simulación. Guarda el menú para aplicar el cambio.";
        }

        private bool GoToMenu(CopyDestination destination)
        {
            if (destination.IsSameMenu(CurrentDestination)) return true;
            if (!ResolvePendingChanges("ir al menú de la entrada")) return false;
            OpenDestination(destination);
            return true;
        }
    }
}
