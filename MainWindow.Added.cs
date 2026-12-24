using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace ShellEd
{
    /// <summary>Lista «Añadido con ShellEd», que reúne lo creado en todos los menús.</summary>
    public partial class MainWindow
    {
        private Func<Window, string, bool> confirmRemoval = (owner, text) => MessageDialog.Show(owner, text, "Añadido con ShellEd", MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No, "Quitar", "Cancelar") == MessageBoxResult.Yes;

        private AddedEntryLog CreateAddedLog() => new(SupportsModernMenu ? modernMenu : null);

        /// <summary>Devuelve la entrada a la que se ha elegido ir, o null.</summary>
        private AddedEntry ShowAdded(Window owner)
        {
            try
            {
                var dialog = new AddedEntriesDialog(CreateAddedLog().Load, RemoveAdded, WindowsPrivileges.IsAdministrator()) { Owner = owner };
                return dialog.ShowDialog() == true ? dialog.Target : null;
            }
            catch (Exception error)
            {
                MessageDialog.Show(owner, "No se pudo consultar lo añadido con ShellEd.\n\n" + error.Message, "Añadido con ShellEd", MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }
        }

        /// <summary>
        /// Quita entradas de cualquier menú. No pasa por el menú abierto, así que se aplica al momento: antes hay que decidir
        /// qué hacer con sus cambios, porque después se vuelve a leer todo.
        /// </summary>
        private bool RemoveAdded(Window owner, IReadOnlyList<AddedEntry> entries)
        {
            UpdatePendingChanges();
            if (!confirmRemoval(owner, DescribeRemoval(entries))) return false;
            if (!ResolvePendingChanges("quitar lo elegido")) return false;

            AddedEntryLog log = CreateAddedLog();
            IList<AddedEntry> before = log.Scan();
            var errors = new List<string>();
            ProgressDialog.Run(this, "Quitando…", () =>
            {
                foreach (AddedEntry entry in entries)
                {
                    try
                    {
                        log.Remove(entry);
                    }
                    catch (Exception error)
                    {
                        errors.Add("• «" + entry.Name + "»: " + error.Message);
                    }
                }
            });
            log.Update(before);
            ReloadMenus();
            if (entries.Any(entry => entry.IsModern && entry.State != AddedEntryState.Missing)) notifyExplorer();
            RefreshPreviewMenu();
            StatusText = errors.Count == 0 ? "Se ha quitado lo elegido en «Añadido con ShellEd»." : "No se ha podido quitar todo lo elegido.";
            if (errors.Count > 0) showSaveErrors("Esto no se ha podido quitar:\n\n" + string.Join("\n", errors));
            return true;
        }

        private string DescribeRemoval(IReadOnlyList<AddedEntry> entries)
        {
            var existing = entries.Where(entry => entry.State != AddedEntryState.Missing).ToList();
            var missing = entries.Except(existing).ToList();
            var parts = new List<string>();
            if (existing.Count > 0)
            {
                parts.Add((existing.Count == 1 ? "¿Quieres quitar esta entrada?" : $"¿Quieres quitar estas {existing.Count} entradas?") + "\n\n" + List(existing));
                parts.Add("Se quitan de Windows al momento, sin pasar por «Guardar menú», y no se pueden deshacer con el historial. Queda una copia en «Entradas quitadas» para recuperarlas.");
                if (existing.Any(entry => entry.State == AddedEntryState.Doubtful)) parts.Add("ShellEd no puede confirmar que la creara: podría ser de otro programa.");
            }
            if (missing.Count > 0) parts.Add((missing.Count == 1 ? "Esta ya no existe y solo se borrará de la lista:" : "Estas ya no existen y solo se borrarán de la lista:") + "\n\n" + List(missing));
            if (HasPendingChanges) parts.Add("El menú abierto tiene cambios sin guardar: antes de quitar nada se te preguntará si los guardas o los deshaces.");
            return string.Join("\n\n", parts);

            static string List(IEnumerable<AddedEntry> items) => string.Join("\n", items.Select(entry => $"• «{entry.Name}» ({entry.MenuType.ToLower()}, {entry.Place})"));
        }

        /// <summary>Abre el menú de la entrada y la elige.</summary>
        private bool GoToAdded(AddedEntry added)
        {
            string parent = added.IsModern ? null : RegistryMenuEntry.GetParentIdentity(added.Path);
            string scope = added.IsModern ? null : RegistryMenuEntry.GetRootScope(added.Path);
            bool isShown = added.IsModern ? IsModernMenu && ModernMenuScope.Matches(added.Node, extendedBaseMode, isDesktopContext, SpecificExtension)
                : IsClassicMenu && IsShownIn(scope, extendedBaseMode, specificScope);
            if (!GoToMenu(isShown ? CurrentDestination : added.IsModern ? ModernMenuScope.GetDestination(added.Node) : RegistryMenuEntry.GetDestination(scope))) return false;

            MenuEntry entry;
            if (added.IsModern)
            {
                var own = modernEntries.Cast<OwnModernMenuEntry>().ToList();
                entry = own.FirstOrDefault(item => AddedEntry.GetIdentity(item.ToNode()) == added.Identity) ?? own.FirstOrDefault(item => item.Slot == added.Slot);
            }
            else
            {
                string identity = @"HKEY_CLASSES_ROOT\" + added.Path;
                entry = parent == null ? FindByIdentity(RootEntries, identity) : FindByIdentity(FindByIdentity(RootEntries, parent)?.Children, identity);
            }
            if (entry == null)
            {
                StatusText = "«" + added.Name + "» no está entre las entradas que se pueden editar de este menú. Puede que la hayas quitado sin guardar.";
                return false;
            }
            RevealEntry(entry);
            return true;
        }

        /// <summary>El registro es solo una ayuda: si no se puede actualizar, guardar el menú tiene que funcionar igual.</summary>
        private IList<AddedEntry> ReadAddedBeforeSaving()
        {
            try
            {
                return CreateAddedLog().Scan();
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void UpdateAddedLog(IList<AddedEntry> before)
        {
            if (before == null) return;
            try
            {
                CreateAddedLog().Update(before);
            }
            catch (Exception)
            {
                // Se pondrá al día la próxima vez.
            }
        }
    }
}
