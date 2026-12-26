using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ShellEd
{
    /// <summary>Mueve entradas a un submenú o fuera de él, y devuelve al menú las que se quitaron.</summary>
    public partial class MainWindow
    {
        private void MoveEntry_Click(object sender, RoutedEventArgs e)
        {
            ContextMenu menu = CreateMoveMenu(SelectedEntry);
            menu.PlacementTarget = (UIElement)sender;
            menu.IsOpen = true;
        }

        private ContextMenu CreateMoveMenu(MenuEntry entry)
        {
            var menu = new ContextMenu { Placement = PlacementMode.Top, MaxHeight = 420 };
            if (entry.IsMenu)
            {
                Add("Un menú no se puede meter en otro", null, false);
                return menu;
            }

            MenuEntry current = GetMenu(entry);
            Add("Primer nivel del menú", null, current != null);
            foreach (MenuEntry target in RootEntries.Where(item => item.CanEdit && item.IsMenu)) Add("Submenú «" + target.Name + "»", target, !ReferenceEquals(target, current));
            return menu;

            void Add(string text, MenuEntry target, bool isEnabled)
            {
                var item = new MenuItem { Header = new TextBlock { Text = text }, IsEnabled = isEnabled };
                item.Click += (sender, e) => MoveEntryTo(entry, target);
                menu.Items.Add(item);
            }
        }

        /// <summary>Mueve un comando a un submenú de este menú, o al primer nivel con null.</summary>
        /// <param name="next">Entrada junto a la que se coloca, o null para ponerla al final.</param>
        /// <param name="placement">Dónde sale en el primer nivel del menú moderno, o Unknown para el sitio de una entrada nueva.</param>
        private bool MoveEntryTo(MenuEntry entry, MenuEntry menu, MenuEntry next = null, bool isBelow = true, ModernPlacement placement = ModernPlacement.Unknown)
        {
            MenuEntry current = GetMenu(entry);
            if (entry?.CanEdit != true || ReferenceEquals(current, menu)) return false;
            if (entry.IsMenu)
            {
                StatusText = "Un menú no se puede meter en otro: los menús tienen un único nivel de submenú.";
                return false;
            }
            if (IsModernMenu && menu == null && (!EnsureModernSlot() || !EnsureModernCertificate())) return false;

            string scopeNote = menu == null || GetExtensions(entry).SequenceEqual(GetExtensions(menu), StringComparer.OrdinalIgnoreCase) ? null
                : GetExtensions(menu).Count == 0 ? " Como su menú, ahora sale en todos los archivos." : " Como su menú, ahora solo sale en los archivos " + string.Join(", ", GetExtensions(menu)) + ".";
            MenuEntry moved;
            try
            {
                // Para Windows es otra entrada: se crea en el sitio nuevo y se quita del anterior.
                MenuEntryCopy copy = MenuEntryCopy.Create(entry, CurrentDestination with { Menu = menu });
                if (copy.Error != null) throw new InvalidOperationException(copy.Error);
                moved = copy.Entry;
                moved.Created = entry.Created;
                if (menu == null)
                {
                    moved.NewEntryScope = GetScope(current);
                    moved.IsExtended = current.IsExtended;
                    if (moved is OwnModernMenuEntry modern)
                    {
                        modern.Scope.Places = ((OwnModernMenuEntry)current).Scope.Places?.ToList();
                        modern.Scope.Extensions = ((OwnModernMenuEntry)current).Scope.Extensions?.ToList();
                        if (placement != ModernPlacement.Unknown) ((IModernPlacement)modern).Placement = placement;
                    }
                }
            }
            catch (Exception error)
            {
                StatusText = "No se pudo mover la entrada: " + error.Message;
                return false;
            }

            movedEntries[moved] = entry;
            undoRedoService.Group(Describe(entry) + (menu == null ? " movido al primer nivel" : " movido a «" + menu.Name + "»"), moved, () =>
            {
                RemoveEntryFromMenu(entry, null);
                OpenLevel(menu);
                InsertNewEntry(moved, null, () => InsertIntoLevel(moved, next, isBelow), false);
            });
            LoadModernIcons(moved);
            StatusText = "«" + entry.Name + "» se ha movido en la simulación." + scopeNote + " Guarda el menú para aplicar el cambio.";
            return true;
        }

        private void OpenLevel(MenuEntry menu)
        {
            if (ReferenceEquals(OpenMenu, menu)) return;
            CloseSubmenu();
            if (menu == null) return;
            if (menu.IsExtended) SetExtendedPreview(true);
            SelectedEntry = menu;
            OpenSubmenu();
        }

        private void InsertIntoLevel(MenuEntry entry, MenuEntry next = null, bool isBelow = true)
        {
            // Una entrada de archivos y carpetas está en los dos menús.
            var targets = IsModernMenu || navigationPath.Count > 0 || entry.IsExtended ? new[] { GetEditableEntries(entry) }.ToList()
                : GetEntryModes(entry, extendedBaseMode).Select(mode => entriesByMode[mode]).ToList();
            foreach (ObservableCollection<MenuEntry> entries in targets)
            {
                int index = next == null ? -1 : entries.IndexOf(next);
                entries.Insert(index < 0 ? entries.Count : isBelow ? index + 1 : index, entry);
            }
        }

        private void RemovedEntries_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                UpdatePendingChanges();
                var dialog = new RemovedEntriesDialog(SupportsModernMenu ? modernMenu : null, DescribeCurrentMenu(), removed => PrepareRecovery(removed).Error, GetDeletionBlock, DeleteRemovedCopies) { Owner = this };
                if (dialog.ShowDialog() == true && !(dialog.UsesCurrentMenu ? RecoverHere(dialog.SelectedEntry) : RecoverEntry(dialog.SelectedEntry)))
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

        /// <summary>Entradas recuperadas en un menú que no era el suyo, sin guardar, con lo que falta para que su copia sobre.</summary>
        private readonly Dictionary<MenuEntry, (RemovedMenuEntry Removed, bool IsComplete)> recoveredHere = new();

        private string DescribeCurrentMenu()
        {
            CopyDestination current = CurrentDestination;
            return (current.IsModern ? "Moderno · " : "Clásico · ") + MenuScopeDescription.Describe(current.ClassicScope)
                + (OpenMenu == null ? null : " · Dentro de «" + OpenMenu.Name + "»");
        }

        /// <summary>Prepara una entrada quitada para el menú que está abierto, o explica por qué no la admite.</summary>
        private (MenuEntryCopy Copy, string Error) PrepareRecovery(RemovedMenuEntry removed)
        {
            try
            {
                CopyDestination destination = CurrentDestination with { Menu = OpenMenu };
                MenuEntry source = removed.IsModern ? ReadRemovedModern(removed) : RegistryMenuEntry.ReadCopy(removed);
                if (source.IsMenu && OpenMenu != null) return (null, "es un menú, y un menú no puede estar dentro de otro. Sal de «" + OpenMenu.Name + "» para recuperarlo aquí.");
                if (!destination.IsModern && destination.Mode == MenuEditorMode.Background && !source.IsMenu && MenuEntryCopy.UsesItem(source))
                {
                    return (null, "usa %1 o %l, que indican el archivo elegido, y en el fondo de una carpeta o en el Escritorio no hay ninguno.");
                }
                MenuEntryCopy copy = MenuEntryCopy.Create(source, destination);
                if (copy.Entry != null) copy.Entry.Created = source.Created;
                return (copy, copy.Error ?? GetCopyBlock(destination));
            }
            catch (Exception error)
            {
                return (null, error.Message);
            }
        }

        /// <summary>Añade una entrada quitada al menú que está abierto, sin guardar y sin salir de él.</summary>
        private bool RecoverHere(RemovedMenuEntry removed)
        {
            var (copy, error) = PrepareRecovery(removed);
            if (error != null)
            {
                StatusText = "No se puede recuperar «" + removed.Name + "» en este menú: " + error;
                return false;
            }

            MenuEntry entry = copy.Entry;
            // Si algo no cabe en este menú, la copia es lo único que lo conserva.
            bool isComplete = removed.IsModern == IsModernMenu && !removed.IsDisabled && (!removed.IsMachine || saveGlobally) && copy.Excluded.Count + copy.Notes.Count == 0;
            recoveredHere[entry] = (removed, isComplete);
            InsertNewEntry(entry, Describe(entry) + " recuperado en este menú", () => InsertIntoLevel(entry), false);
            LoadModernIcons(entry);
            StatusText = "«" + entry.Name + "» se ha recuperado en este menú, sin guardar. Guarda el menú para aplicar el cambio."
                + (isComplete ? null : " Su copia seguirá en «Entradas quitadas».") + string.Concat(copy.Excluded.Concat(copy.Notes).Select(note => "\n• " + note));
            return true;
        }

        /// <summary>Lo que ya está guardado en otro menú deja de estar en «Entradas quitadas».</summary>
        private void ForgetRecoveredCopies()
        {
            foreach (var (entry, (removed, isComplete)) in recoveredHere.Where(item => IsSaved(item.Key)).ToList())
            {
                recoveredHere.Remove(entry);
                if (!isComplete) continue;
                if (removed.IsModern) modernMenu.DeleteRemoved(removed.Id);
                else RemovedEntryStore.Forget(removed.Id);
            }
        }

        private OwnModernMenuEntry ReadRemovedModern(RemovedMenuEntry removed)
        {
            ModernMenuNode node = modernMenu.ReadRemoved(removed.Id);
            OwnModernMenuEntry entry = OwnModernMenuEntry.FromNode(node);
            entry.SetDefaultPlacement();
            if (node.InMainMenu is { } isMain && ModernMenuPreferences.IsSupported)
            {
                ((IModernPlacement)entry).Placement = isMain ? ModernPlacement.MainMenu : ModernPlacement.Extensions;
            }
            return entry;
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
                entry = ReadRemovedModern(removed);
                entry.RemovedCopy = removed.Id;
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
            InsertNewEntry(entry, Describe(entry) + " recuperado", () => InsertIntoLevel(entry), false);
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
