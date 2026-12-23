using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace ShellEd
{
    /// <summary>
    /// Cambios sin guardar del menú que se está editando. Se conservan al cambiar de elemento, y solo se pregunta qué
    /// hacer con ellos al pasar a otro menú o cerrar. Así, siempre son de un único menú.
    /// </summary>
    public partial class MainWindow
    {
        private IReadOnlyCollection<MenuEntry> pendingEntries = new HashSet<MenuEntry>();
        private IReadOnlyCollection<MenuEntry> reorderedMenus = new HashSet<MenuEntry>();
        private bool isRootReordered;

        /// <summary>Muestra los errores al guardar. Las pruebas lo sustituyen.</summary>
        private Action<string> showSaveErrors;

        public int PendingCount { get; private set; }
        public bool HasPendingChanges => PendingCount > 0;
        public bool CanSaveSelection => SelectedEntry?.IsPending == true;
        public string SaveAllText => HasPendingChanges ? $"Guardar todos ({PendingCount})" : "Guardar todos";

        /// <summary>Entradas propias o editables de todos los menús de este tipo.</summary>
        private IEnumerable<MenuEntry> EditableRoots => IsModernMenu ? modernEntries : entriesByMode.Values.SelectMany(entries => entries).Distinct();

        private static bool HasOwnChanges(MenuEntry entry) =>
            entry is OwnModernMenuEntry modern ? modern.HasOwnChanges : RegistryMenuEntry.HasOwnChanges(entry);

        /// <summary>Compara el menú con lo guardado y marca los elementos pendientes.</summary>
        private void UpdatePendingChanges()
        {
            var pending = new HashSet<MenuEntry>();
            var reordered = new HashSet<MenuEntry>();
            ISet<string> scopes = IsClassicMenu ? RegistryMenuEntry.GetReorderedScopes(entriesByMode) : null;
            isRootReordered = IsModernMenu ? ModernMenuChanges.IsReordered(modernEntries.Cast<OwnModernMenuEntry>()) : scopes.Any(IsRootScope);
            foreach (MenuEntry entry in EditableRoots)
            {
                foreach (MenuEntry child in entry.Children) Mark(child, HasOwnChanges(child));
                bool isReordered = entry.IsMenu && (IsModernMenu ? ModernMenuChanges.IsMenuReordered(entry) : scopes.Any(scope => IsScopeOf(scope, entry)));
                if (isReordered) reordered.Add(entry);
                bool hasOwnChanges = HasOwnChanges(entry);
                Mark(entry, hasOwnChanges || isReordered || entry.Children.Any(child => child.IsPending));
                if (!hasOwnChanges && !isReordered) pending.Remove(entry);
            }

            void Mark(MenuEntry entry, bool isPending)
            {
                entry.IsPending = isPending;
                if (isPending) pending.Add(entry);
                else entry.SaveError = null;
            }

            foreach (MenuEntry entry in ShownEntries.Where(entry => !entry.CanEdit))
            {
                entry.IsPending = IsOtherAppPending(entry);
                if (!entry.IsPending) entry.SaveError = null;
            }
            foreach (ModernSampleEntry group in previewMenuEntries.OfType<ModernSampleEntry>()) group.IsPending = group.Children.Any(entry => entry.IsPending);            pendingEntries = pending;
            reorderedMenus = reordered;
            PendingCount = pending.Count + (isRootReordered ? 1 : 0) + externalCommands.Pending.Count + modernPlacements.Count + extensions.PendingCount;
            OnPropertyChanged(nameof(PendingCount));
            OnPropertyChanged(nameof(HasPendingChanges));
            OnPropertyChanged(nameof(CanSaveSelection));
            OnPropertyChanged(nameof(SaveAllText));
        }

        private bool IsOtherAppPending(MenuEntry entry) => entry.VisibilitySetting?.Changed == true
            || (entry is ModernMenuEntry { Family: { } family } && modernPlacements.ContainsKey(family));

        private static bool IsRootScope(string scope) => scope.IndexOf(@"\shell\", StringComparison.OrdinalIgnoreCase) < 0;

        private static bool IsScopeOf(string scope, MenuEntry menu) => menu.RegistryMetadata?.Locations
            .Any(location => scope.StartsWith(location.ScopePath + "\\" + location.KeyName + "\\", StringComparison.OrdinalIgnoreCase)) == true;

        /// <summary>Guarda el elemento elegido. De un menú, también su contenido y el orden de sus elementos.</summary>
        private bool SaveSelectedEntry()
        {
            UpdatePendingChanges();
            MenuEntry entry = SelectedEntry;
            if (entry?.IsPending != true) return true;
            SaveElements(pendingEntries.Where(item => ReferenceEquals(item, entry) || entry.Children.Contains(item)).ToHashSet(), entry);
            return !entry.IsPending;
        }

        /// <summary>Guarda todos los cambios del menú. Devuelve falso si alguno sigue pendiente.</summary>
        private bool SaveChanges()
        {
            UpdatePendingChanges();
            SaveElements(pendingEntries.ToHashSet(), null);
            return !HasPendingChanges;
        }

        /// <param name="only">Elemento al que se limita, o null para guardar también el orden del menú y lo de otras aplicaciones.</param>
        private void SaveElements(HashSet<MenuEntry> elements, MenuEntry only)
        {
            var errors = new Dictionary<MenuEntry, string>();
            var otherErrors = new List<string>();
            int previousCount = PendingCount;
            foreach (MenuEntry entry in elements) entry.SaveError = null;
            foreach (MenuEntry entry in elements.ToList())
            {
                if (MenuEntryValidator.GetError(entry) is not { } error) continue;
                errors[entry] = error;
                elements.Remove(entry);
            }
            foreach (MenuEntry child in elements.Where(entry => GetMenu(entry) is { } menu && IsNew(menu) && MenuEntryValidator.GetError(menu) != null).ToList())
            {
                errors[child] = RegistryMenuEntry.UnsavedMenuMessage;
                elements.Remove(child);
            }

            bool changed = false, orderChanged = false, needsExplorerRestart = false;
            try
            {
                if (IsModernMenu) SaveModernEntries(elements, only, errors);
                else orderChanged = SaveClassicEntries(elements, only, errors);
            }
            catch (Exception error)
            {
                otherErrors.Add(error.Message);
            }

            foreach (string family in modernPlacements.Keys.Where(family => only == null || (only as ModernMenuEntry)?.Family == family).ToList())
            {
                try
                {
                    ModernMenuPreferences.WritePlacement(family, modernPlacements[family]);
                    modernPlacements.Remove(family);
                }
                catch (Exception error)
                {
                    otherErrors.Add(error.Message);
                }
            }

            var settingErrors = new Dictionary<CommandVisibility, string>();
            changed |= externalCommands.Save(externalCommands.Pending.Where(setting => only == null || only.VisibilitySetting == setting), settingErrors);
            foreach (var (setting, error) in settingErrors)
            {
                if (previewMenuEntries.FirstOrDefault(entry => entry.VisibilitySetting == setting) is { } entry) errors[entry] = error;
                else otherErrors.Add(setting.Path + ": " + error);
            }

            try
            {
                if (only == null) changed |= extensions.Save(out needsExplorerRestart);
            }
            catch (Exception error)
            {
                otherErrors.Add(error.Message);
            }

            try
            {
                FinishSaving(orderChanged, changed);
            }
            catch (Exception error)
            {
                otherErrors.Add("No se pudo actualizar la vista: " + error.Message);
            }
            foreach (var (entry, error) in errors) entry.SaveError = error;
            int saved = Math.Max(0, previousCount - PendingCount);
            if (errors.Count + otherErrors.Count > 0)
            {
                StatusText = (saved > 0 ? $"Guardados: {saved}. " : null) + $"Sin guardar: {PendingCount}. Siguen pendientes y puedes corregirlos.";
                showSaveErrors("Esto no se ha podido guardar y sigue pendiente:\n\n"
                    + string.Join("\n", errors.Select(item => "• «" + item.Key.Name + "»: " + item.Value).Concat(otherErrors.Select(error => "• " + error)))
                    + (saved > 0 ? "\n\nLo demás se ha guardado." : null));
                if (errors.Count > 0) RevealEntry(errors.Keys.First());
            }
            else
            {
                StatusText = GetSavedText(only);
            }
            if (needsExplorerRestart) OfferExplorerRestart();
        }

        private string GetSavedText(MenuEntry only)
        {
            string text = (only != null ? "«" + only.Name + "» se ha guardado" : "Cambios guardados") + (IsModernMenu ? " en el menú moderno de este usuario."
                : saveGlobally ? " en el Registro global. La visibilidad y la posición de otros programas se guardan para este usuario."
                : " en el Registro de este usuario.");
            if (HasPendingChanges) text += $" Quedan {PendingCount} sin guardar.";
            return (only?.IsEmptyMenu ?? CurrentEntries.Any(entry => entry.IsEmptyMenu))
                ? text + " Los menús vacíos no saldrán hasta que les añadas un elemento." : text;
        }

        private static bool IsNew(MenuEntry entry) => entry is OwnModernMenuEntry modern ? modern.Slot == 0 : entry.RegistryMetadata == null;

        private MenuEntry GetMenu(MenuEntry entry) => EditableRoots.FirstOrDefault(menu => menu.Children.Contains(entry));


        private bool SaveClassicEntries(ICollection<MenuEntry> elements, MenuEntry only, IDictionary<MenuEntry, string> errors)
        {
            if (elements.Count == 0 && (only != null || !isRootReordered)) return false;
            ISet<string> reordered = RegistryMenuEntry.GetReorderedScopes(entriesByMode);
            // Al guardar solo un elemento, el orden que se haya cambiado en otro sitio sigue pendiente.
            return RegistryMenuEntry.Save(entriesByMode, elements,
                scope => only == null || !reordered.Contains(scope) || IsScopeOf(scope, only), saveGlobally, errors);
        }

        private void SaveModernEntries(ICollection<MenuEntry> elements, MenuEntry only, IDictionary<MenuEntry, string> errors)
        {
            if (elements.Count == 0 && (only != null || !isRootReordered)) return;
            var changes = new ModernMenuChanges(modernMenu, modernEntries.Cast<OwnModernMenuEntry>().ToList());
            void Save(ICollection<MenuEntry> chosen, bool savesRootOrder) => changes.Save(chosen,
                menu => menu == null ? savesRootOrder : only == null || ReferenceEquals(menu, only) || !reorderedMenus.Contains(menu),
                action => ProgressDialog.Run(this, "Guardando el menú moderno…", action), errors);

            try
            {
                Save(elements, only == null || !isRootReordered);
            }
            catch (Exception) when (elements.Count > 1)
            {
                // Se guarda todo o nada: por separado, solo se queda pendiente lo que falle.
                foreach (var group in elements.GroupBy(entry => GetMenu(entry) ?? entry).ToList())
                {
                    try
                    {
                        Save(group.ToHashSet(), false);
                    }
                    catch (Exception error)
                    {
                        foreach (MenuEntry entry in group) errors[entry] = error.Message;
                    }
                }
                if (only == null) Save(new HashSet<MenuEntry>(), true);
            }
            catch (Exception error) when (elements.Count == 1)
            {
                errors[elements.First()] = error.Message;
            }
        }

        /// <summary>Olvida los cambios que ya están guardados y actualiza la vista previa.</summary>
        private void FinishSaving(bool orderChanged, bool visibilityChanged)
        {
            UpdatePendingChanges();
            bool savesMachine = saveGlobally && IsClassicMenu;
            if ((orderChanged || savesMachine) && !HasPendingChanges)
            {
                // Vuelve a leer lo que ha quedado en el Registro. Con algo pendiente se perdería.
                undoRedoService.Clear();
                ReloadEntriesFromRegistry();
            }
            undoRedoService.Forget((owner, isOrder) => !IsUnsaved(owner, isOrder));
            if (visibilityChanged || orderChanged || savesMachine) RefreshPreviewMenu();
            else RefreshPreviewLocally();
        }

        private bool IsUnsaved(object owner, bool isOrder)
        {
            if (owner is not MenuEntry entry) return extensions.PendingCount > 0;
            if (isOrder) return GetMenu(entry) is { } menu ? reorderedMenus.Contains(menu) : isRootReordered;
            return entry.CanEdit ? HasOwnChanges(entry) : IsOtherAppPending(entry);
        }

        /// <summary>Pregunta qué hacer con los cambios antes de salir del menú. Devuelve falso si hay que quedarse.</summary>
        private bool ResolvePendingChanges(string message)
        {
            if (!HasPendingChanges)
            {
                DiscardPendingChanges();
                return true;
            }

            isResolvingChanges = true;
            MessageBoxResult result;
            try
            {
                result = MessageDialog.Show(this, message, "Cambios sin guardar", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
            }
            finally
            {
                isResolvingChanges = false;
            }

            if (result == MessageBoxResult.Yes) return SaveChanges();
            if (result == MessageBoxResult.No) DiscardPendingChanges();
            return result == MessageBoxResult.No;
        }

        private void DiscardPendingChanges()
        {
            if (isDiscardingChanges) return;
            isDiscardingChanges = true;
            try
            {
                while (undoRedoService.Undo()) { }
                undoRedoService.Clear();
            }
            finally
            {
                isDiscardingChanges = false;
            }
        }

        private void UndoLastChange()
        {
            MoveInHistory(undoRedoService.UndoOwner, undoRedoService.Undo, "Se deshizo el último cambio.");
        }

        private void RedoLastChange()
        {
            MoveInHistory(undoRedoService.RedoOwner, undoRedoService.Redo, "Se rehizo el último cambio.");
        }

        /// <summary>Deshace o rehace un cambio y deja elegido el elemento al que afecta, aunque esté en un submenú.</summary>
        private void MoveInHistory(object owner, Func<bool> move, string status)
        {
            undoRedoService.BreakMerge();
            RevealEntry(owner as MenuEntry);
            if (!move()) return;
            LeaveMissingSubmenu();
            RevealEntry(owner as MenuEntry);
            StatusText = status;
        }

        /// <summary>Elige una entrada y abre antes el submenú que la contiene. Si ya no está, no cambia nada.</summary>
        private void RevealEntry(MenuEntry entry)
        {
            if (entry == null || ReferenceEquals(SelectedEntry, entry)) return;
            IList<MenuEntry> roots = CreateModeEntries(currentMode);
            MenuEntry menu = roots.FirstOrDefault(item => item.Children.Contains(entry));
            if (menu == null && !roots.Contains(entry))
            {
                entry = ShownEntries.FirstOrDefault(item => ReferenceEquals(item, entry)
                    || (entry.VisibilitySetting != null && item.VisibilitySetting == entry.VisibilitySetting));
                if (entry == null) return;
            }

            if (IsClassicMenu && entry.IsExtended) SetExtendedPreview(true);
            if (!ReferenceEquals(navigationPath.LastOrDefault(), menu))
            {
                CloseSubmenu();
                if (menu != null)
                {
                    SelectedEntry = menu;
                    OpenSubmenu();
                }
            }
            SelectedEntry = entry;
        }

        private void SaveEntry_Click(object sender, RoutedEventArgs e) => SaveSelectedEntry();

        private void SaveAll_Click(object sender, RoutedEventArgs e) => SaveChanges();
    }
}
