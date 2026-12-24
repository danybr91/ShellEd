using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace ShellEd
{
    /// <summary>
    /// Cambios sin guardar del menú que se está editando. Nada llega a Windows hasta guardar el menú, tampoco lo que se
    /// quita. Se pregunta qué hacer con ellos al pasar a otro menú o cerrar, así que siempre son de un único menú.
    /// </summary>
    public partial class MainWindow
    {
        private IReadOnlyCollection<MenuEntry> pendingEntries = new HashSet<MenuEntry>();
        private IReadOnlyCollection<MenuEntry> reorderedMenus = new HashSet<MenuEntry>();
        private bool isRootReordered;

        /// <summary>Todas las entradas que han estado en el menú, con el submenú que las contiene, o null.</summary>
        private readonly Dictionary<MenuEntry, MenuEntry> knownEntries = new Dictionary<MenuEntry, MenuEntry>();

        /// <summary>Entradas guardadas que ya no están en el menú, con el submenú del que se han quitado, o null.</summary>
        private IReadOnlyDictionary<MenuEntry, MenuEntry> removedEntries = new Dictionary<MenuEntry, MenuEntry>();

        /// <summary>Entradas que han cambiado de submenú, con la original que sustituyen.</summary>
        private readonly Dictionary<MenuEntry, MenuEntry> movedEntries = new Dictionary<MenuEntry, MenuEntry>();

        /// <summary>Algo no se pudo guardar, quizá porque ha cambiado fuera de ShellEd: al refrescar hay que leerlo todo.</summary>
        private bool needsReload;

        /// <summary>Muestra los errores al guardar. Las pruebas lo sustituyen, como las dos preguntas siguientes.</summary>
        private Action<string> showSaveErrors;
        private Func<string, MessageBoxResult> askPendingChanges;
        private Func<string, bool> confirmOverwrite;
        private Action notifyExplorer = ExplorerMenus.NotifyChanged;

        public int PendingCount { get; private set; }
        public bool HasPendingChanges => PendingCount > 0;
        public string SaveMenuText => HasPendingChanges ? $"Guardar menú ({PendingCount})" : "Guardar menú";

        /// <summary>Entradas propias o editables de todos los menús de este tipo.</summary>
        private IEnumerable<MenuEntry> EditableRoots => IsModernMenu ? modernEntries : entriesByMode.Values.SelectMany(entries => entries).Distinct();

        private static bool HasOwnChanges(MenuEntry entry) =>
            entry is OwnModernMenuEntry modern ? modern.HasOwnChanges : RegistryMenuEntry.HasOwnChanges(entry);

        /// <summary>Compara el menú con lo guardado y marca los elementos pendientes.</summary>
        private void UpdatePendingChanges()
        {
            var pending = new HashSet<MenuEntry>();
            var reordered = new HashSet<MenuEntry>();
            removedEntries = FindRemovedEntries();
            ISet<string> scopes = IsClassicMenu ? RegistryMenuEntry.GetReorderedScopes(entriesByMode) : null;
            isRootReordered = IsModernMenu ? ModernMenuChanges.IsReordered(modernEntries.Cast<OwnModernMenuEntry>()) : scopes.Any(IsRootScope);
            foreach (MenuEntry entry in EditableRoots)
            {
                foreach (MenuEntry child in entry.Children) Mark(child, HasOwnChanges(child));
                bool isReordered = entry.IsMenu && (IsModernMenu ? ModernMenuChanges.IsMenuReordered(entry) : scopes.Any(scope => IsScopeOf(scope, entry)));
                if (isReordered) reordered.Add(entry);
                bool hasOwnChanges = HasOwnChanges(entry);
                Mark(entry, hasOwnChanges || isReordered || entry.Children.Any(child => child.IsPending) || removedEntries.Values.Contains(entry));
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
            UpdateScopeTags();
            foreach (ModernSampleEntry group in previewMenuEntries.OfType<ModernSampleEntry>()) group.IsPending = group.Children.Any(entry => entry.IsPending);
            pendingEntries = pending;
            reorderedMenus = reordered;
            // Mover una entrada a un submenú la quita de un sitio y la crea en otro, pero es un solo cambio.
            int moved = movedEntries.Count(item => pending.Contains(item.Key) && removedEntries.ContainsKey(item.Value));
            PendingCount = pending.Count + removedEntries.Count - moved + (isRootReordered ? 1 : 0)
                + externalCommands.Pending.Count + modernPlacements.Count + extensions.PendingCount;
            OnPropertyChanged(nameof(PendingCount));
            OnPropertyChanged(nameof(HasPendingChanges));
            OnPropertyChanged(nameof(SaveMenuText));
        }

        /// <summary>Busca lo guardado que ya no está en el menú. De un menú quitado no se cuenta además su contenido.</summary>
        private Dictionary<MenuEntry, MenuEntry> FindRemovedEntries()
        {
            var roots = EditableRoots.ToHashSet();
            foreach (MenuEntry root in roots)
            {
                knownEntries[root] = null;
                foreach (MenuEntry child in root.Children) knownEntries[child] = root;
            }
            return knownEntries.Where(item => (item.Key is OwnModernMenuEntry) == IsModernMenu && IsSaved(item.Key) && IsLoaded(item.Value ?? item.Key)
                && (item.Value == null ? !roots.Contains(item.Key) : roots.Contains(item.Value) && !item.Value.Children.Contains(item.Key))).ToDictionary();

            // Las de otra extensión no están en el menú, pero tampoco se han quitado.
            bool IsLoaded(MenuEntry root) => root is OwnModernMenuEntry || !IsSpecificScope(RegistryMenuEntry.GetSavedScope(root)) || RegistryMenuEntry.HasScope(root, specificScope);
        }

        private static bool IsSpecificScope(string scope) => scope != null && (scope.Equals(RegistryMenuEntry.DesktopScope, StringComparison.OrdinalIgnoreCase)
            || scope.StartsWith(RegistryMenuEntry.ExtensionScopePrefix, StringComparison.OrdinalIgnoreCase));

        private static string GetScope(MenuEntry entry) => RegistryMenuEntry.GetScope(entry);

        private static bool IsSaved(MenuEntry entry) => entry is OwnModernMenuEntry modern ? modern.Slot > 0 || modern.SavedIndex >= 0
            : entry.RegistryMetadata != null && !RegistryMenuEntry.IsRemoved(entry);

        private bool IsOtherAppPending(MenuEntry entry) => entry.VisibilitySetting?.Changed == true
            || (entry is ModernMenuEntry { Family: { } family } && modernPlacements.ContainsKey(family));

        private static bool IsRootScope(string scope) => scope.IndexOf(@"\shell\", StringComparison.OrdinalIgnoreCase) < 0;

        private static bool IsScopeOf(string scope, MenuEntry menu) => menu.RegistryMetadata?.Locations
            .Any(location => scope.StartsWith(location.ScopePath + "\\" + location.KeyName + "\\", StringComparison.OrdinalIgnoreCase)) == true;

        /// <summary>Guarda todos los cambios del menú. Devuelve falso si alguno sigue pendiente.</summary>
        private bool SaveChanges()
        {
            UpdatePendingChanges();
            if (!HasPendingChanges) return true;

            var elements = pendingEntries.ToHashSet();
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
            foreach (MenuEntry child in elements.Where(entry => GetMenu(entry) is { } menu && !IsSaved(menu) && MenuEntryValidator.GetError(menu) != null).ToList())
            {
                errors[child] = RegistryMenuEntry.UnsavedMenuMessage;
                elements.Remove(child);
            }

            var placements = GetSavedPlacements();
            bool changed = false, orderChanged = false, needsExplorerRestart = false;
            try
            {
                List<MenuEntry> conflicts = IsModernMenu ? CreateModernChanges().FindExternalChanges(elements)
                    : elements.Where(entry => RegistryMenuEntry.HasExternalChanges(entry, false))
                        .Concat(removedEntries.Keys.Where(entry => RegistryMenuEntry.HasExternalChanges(entry, true))).ToList();
                if (conflicts.Count > 0 && !confirmOverwrite("Esto ha cambiado fuera de ShellEd desde que se leyó el menú:\n\n"
                    + string.Join("\n", conflicts.Select(entry => "• «" + entry.Name + "»"))
                    + "\n\n¿Quieres guardar de todos modos y sustituirlo por lo que ves aquí?"))
                {
                    StatusText = "No se ha guardado nada. «Refrescar» vuelve a leer el menú de Windows.";
                    needsReload = true;
                    return false;
                }

                IList<AddedEntry> before = ReadAddedBeforeSaving();
                try
                {
                    if (IsModernMenu) SaveModernEntries(elements, errors);
                    else orderChanged = SaveClassicEntries(elements, errors);
                }
                finally
                {
                    UpdateAddedLog(before);
                }
            }
            catch (Exception error)
            {
                otherErrors.Add(error.Message);
            }

            foreach (string family in modernPlacements.Keys.ToList())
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

            // Va al final: el Explorador tiene que encontrar ya los paquetes y dónde sale cada uno.
            if (!placements.SequenceEqual(GetSavedPlacements())) notifyExplorer();

            var settingErrors = new Dictionary<CommandVisibility, string>();
            changed |= externalCommands.Save(externalCommands.Pending, settingErrors);
            foreach (var (setting, error) in settingErrors)
            {
                if (previewMenuEntries.FirstOrDefault(entry => entry.VisibilitySetting == setting) is { } entry) errors[entry] = error;
                else otherErrors.Add(setting.Path + ": " + error);
            }

            try
            {
                changed |= extensions.Save(out needsExplorerRestart);
            }
            catch (Exception error)
            {
                otherErrors.Add(error.Message);
            }

            bool hasRemoved = removedEntries.Count > 0;
            bool hasErrors = errors.Count + otherErrors.Count > 0;
            try
            {
                FinishSaving(orderChanged, changed, !hasErrors);
            }
            catch (Exception error)
            {
                otherErrors.Add("No se pudo actualizar la vista: " + error.Message);
                hasErrors = true;
            }

            foreach (var (entry, error) in errors) entry.SaveError = error;
            int saved = Math.Max(0, previousCount - PendingCount);
            if (hasErrors)
            {
                needsReload = true;
                StatusText = (saved > 0 ? $"Guardados: {saved}. " : null) + $"Sin guardar: {PendingCount}. Siguen pendientes y puedes corregirlos o deshacerlos.";
                showSaveErrors("Esto no se ha podido guardar y sigue pendiente:\n\n"
                    + string.Join("\n", errors.Select(item => "• «" + item.Key.Name + "»: " + item.Value).Concat(otherErrors.Select(error => "• " + error)))
                    + (saved > 0 ? "\n\nLo demás se ha guardado." : null));
                if (errors.Keys.FirstOrDefault(entry => !removedEntries.ContainsKey(entry)) is { } failed) RevealEntry(failed);
            }
            else
            {
                StatusText = GetSavedText() + (hasRemoved ? " Lo que has quitado está en «Entradas quitadas»." : null);
            }
            if (needsExplorerRestart) OfferExplorerRestart();
            return !HasPendingChanges;
        }

        /// <summary>Paquetes que Windows tiene del menú moderno y dónde salen, también los pendientes de otras aplicaciones.</summary>
        private List<(string Family, string Extensions, ModernPlacement Placement)> GetSavedPlacements() => modernEntries.Concat(removedEntries.Keys)
            .OfType<OwnModernMenuEntry>().Where(entry => entry.Slot > 0).Select(entry => (((IModernPlacement)entry).Family, entry.SavedExtensions)).Order()
            .Concat(modernPlacements.Keys.Select(family => (family, string.Empty)))
            .Select(item => (item.Item1, item.Item2, ModernMenuPreferences.ReadPlacement(item.Item1))).ToList();

        private string GetSavedText()
        {
            string text = "Menú guardado" + (IsModernMenu ? " para este usuario."
                : saveGlobally ? " en el Registro global. La visibilidad y la posición de otros programas se guardan para este usuario."
                : " en el Registro de este usuario.");
            return CurrentEntries.Any(entry => entry.IsEmptyMenu)
                ? text + " Los menús vacíos no saldrán hasta que les añadas un elemento." : text;
        }

        private MenuEntry GetMenu(MenuEntry entry) => EditableRoots.FirstOrDefault(menu => menu.Children.Contains(entry));

        /// <summary>Primero se quita, y si algo no se puede quitar o guardar se sigue con lo demás.</summary>
        private bool SaveClassicEntries(ICollection<MenuEntry> elements, IDictionary<MenuEntry, string> errors)
        {
            // El contenido de un menú que también vuelve ahora no está en el Registro hasta que se guarda el menú.
            var later = removedEntries.Where(item => item.Value != null && RegistryMenuEntry.IsRemoved(item.Value)).Select(item => item.Key).ToList();
            foreach (MenuEntry entry in removedEntries.Keys.Except(later)) Remove(entry);
            bool orderChanged = false;
            if (elements.Count > 0 || isRootReordered || reorderedMenus.Count > 0)
            {
                orderChanged = RegistryMenuEntry.Save(entriesByMode, elements, saveGlobally, errors);
            }
            foreach (MenuEntry entry in later.Where(entry => !RegistryMenuEntry.IsRemoved(removedEntries[entry])))
            {
                RegistryMenuEntry.FollowMenu(entry, removedEntries[entry]);
                Remove(entry);
            }
            return orderChanged;

            void Remove(MenuEntry entry)
            {
                try
                {
                    RegistryMenuEntry.Remove(entry, saveGlobally);
                }
                catch (Exception error)
                {
                    errors[entry] = "No se pudo quitar: " + error.Message;
                }
            }
        }

        private ModernMenuChanges CreateModernChanges() => new(modernMenu, modernEntries.Cast<OwnModernMenuEntry>().ToList(), removedEntries);

        private void SaveModernEntries(ICollection<MenuEntry> elements, IDictionary<MenuEntry, string> errors)
        {
            var removals = removedEntries.Keys.ToList();
            if (elements.Count + removals.Count == 0 && !isRootReordered) return;
            ModernMenuChanges changes = CreateModernChanges();
            void Save(ICollection<MenuEntry> chosen, ICollection<MenuEntry> removed, bool savesRootOrder) => changes.Save(chosen, removed, savesRootOrder,
                action => ProgressDialog.Run(this, "Guardando el menú moderno…", action), errors);

            try
            {
                Save(elements, removals, true);
            }
            catch (Exception) when (elements.Count + removals.Count > 1)
            {
                // Se guarda todo o nada: por separado, solo se queda pendiente lo que falle. Primero, lo que libera huecos.
                foreach (MenuEntry entry in removals) SavePart(Array.Empty<MenuEntry>(), new[] { entry });
                foreach (var group in elements.GroupBy(entry => GetMenu(entry) ?? entry).ToList()) SavePart(group.ToHashSet(), Array.Empty<MenuEntry>());
                Save(Array.Empty<MenuEntry>(), Array.Empty<MenuEntry>(), true);
            }
            catch (Exception error) when (elements.Count + removals.Count == 1)
            {
                errors[elements.Concat(removals).First()] = error.Message;
            }

            void SavePart(ICollection<MenuEntry> chosen, ICollection<MenuEntry> removed)
            {
                try
                {
                    Save(chosen, removed, false);
                }
                catch (Exception error)
                {
                    foreach (MenuEntry entry in chosen.Concat(removed)) errors[entry] = error.Message;
                }
            }
        }

        /// <summary>Si se ha guardado todo, el historial empieza de nuevo. Después actualiza la vista previa.</summary>
        private void FinishSaving(bool orderChanged, bool visibilityChanged, bool isComplete)
        {
            if (IsClassicMenu)
            {
                isSynchronizing = true;
                try
                {
                    RegistryMenuEntry.Synchronize(entriesByMode, specificScope, isComplete);
                }
                finally
                {
                    isSynchronizing = false;
                }
            }
            // Lo que se quitó de un menú que después se ha quitado entero ya no está guardado.
            foreach (var item in knownEntries.Where(item => item.Value is OwnModernMenuEntry { Slot: 0 })) ((OwnModernMenuEntry)item.Key).ForgetRemovedMenu();

            ForgetRecoveredCopies();
            UpdatePendingChanges();
            if (!HasPendingChanges)
            {
                recoveredHere.Clear();
                undoRedoService.Clear();
                needsReload = false;
                // Lo quitado ya solo se recupera de su copia.
                foreach (MenuEntry entry in knownEntries.Keys.Where(entry => entry is OwnModernMenuEntry ? !IsSaved(entry) : RegistryMenuEntry.IsRemoved(entry)).ToList())
                {
                    knownEntries.Remove(entry);
                }
            }
            RefreshModeEntries();
            if (visibilityChanged || orderChanged || (saveGlobally && IsClassicMenu)) RefreshPreviewMenu();
            else RefreshPreviewLocally();
        }

        /// <summary>Pregunta qué hacer con los cambios antes de salir del menú. Devuelve falso si hay que quedarse.</summary>
        /// <param name="action">Lo que se va a hacer, para la pregunta: «antes de…».</param>
        private bool ResolvePendingChanges(string action)
        {
            UpdatePendingChanges();
            if (!HasPendingChanges) return true;

            isResolvingChanges = true;
            MessageBoxResult result;
            try
            {
                result = askPendingChanges((PendingCount == 1 ? "Hay un cambio sin guardar" : $"Hay {PendingCount} cambios sin guardar")
                    + $" en este menú. ¿Qué quieres hacer antes de {action}?");
            }
            finally
            {
                isResolvingChanges = false;
            }

            if (result == MessageBoxResult.Yes) return SaveChanges();
            if (result == MessageBoxResult.No) DiscardPendingChanges();
            return result == MessageBoxResult.No;
        }

        /// <summary>
        /// Vuelve a lo guardado y permite rehacerlo. Si antes se guardó solo una parte, el principio del historial no es lo
        /// guardado y hay que volver a leerlo.
        /// </summary>
        private void DiscardPendingChanges()
        {
            isDiscardingChanges = true;
            try
            {
                undoRedoService.Move(0);
            }
            finally
            {
                isDiscardingChanges = false;
            }

            UpdatePendingChanges();
            if (HasPendingChanges) ReloadMenus();
            LeaveMissingEntries();
        }

        /// <summary>Vuelve a leer todo de Windows. Las entradas son otras, así que los historiales empiezan de nuevo.</summary>
        private void ReloadMenus()
        {
            LoadModernEntries();
            ReloadEntriesFromRegistry();
            extensions.Reset();
            externalCommands.Reset();
            modernPlacements.Clear();
            ClearHistories();
            needsReload = false;
            UpdatePendingChanges();
        }

        /// <summary>Indica si lo que hay en Windows sigue siendo lo que ShellEd leyó o guardó.</summary>
        private bool IsUpToDate()
        {
            if (needsReload || !RegistryMenuEntry.IsUpToDate(entriesByMode, specificScope)) return false;
            if (!SupportsModernMenu) return true;
            var saved = modernMenu.Load(out int unreadable);
            return unreadable == unreadableModernEntries && saved.Select(item => (item.Slot, item.Node.ToJson()))
                .SequenceEqual(modernEntries.Cast<OwnModernMenuEntry>().Select(entry => (entry.Slot, entry.ToNode().ToJson())));
        }

        private void SaveMenu_Click(object sender, RoutedEventArgs e) => SaveChanges();
    }
}
