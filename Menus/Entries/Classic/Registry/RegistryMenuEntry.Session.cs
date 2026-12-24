using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ShellEd
{
    /// <summary>Relación entre las entradas que se están editando y lo que hay en el Registro.</summary>
    public sealed partial class RegistryMenuEntry
    {
        /// <summary>Entradas quitadas del Registro que pueden volver, con el identificador de su copia, o null si no la tienen.</summary>
        private static readonly Dictionary<string, string> removedCopies = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Indica si la entrada ya no está en el Registro porque se quitó con ShellEd.</summary>
        internal static bool IsRemoved(MenuEntry entry)
        {
            string identity = entry.RegistryMetadata?.Locations.FirstOrDefault()?.Identity;
            return identity != null && removedCopies.ContainsKey(identity);
        }

        internal static void ForgetRemoved() => removedCopies.Clear();

        /// <summary>Devuelve al Registro una entrada quitada, con todo lo que tenía. Los cambios se escriben después.</summary>
        private static void RestoreRemoved(MenuEntryRegistryLocation location, bool globally)
        {
            string id = removedCopies[location.Identity];
            string path = location.ScopePath + "\\" + location.KeyName;
            RemovedMenuEntry copy = RemovedEntryStore.Find(id);
            if (copy?.IsDisabled != true && Exists(path))
            {
                // Otro programa la ha creado entretanto y se ha aceptado sustituirla: también queda una copia.
                RemovedEntryStore.Remove(location, globally);
            }

            if (copy != null)
            {
                RemovedEntryStore.Restore(copy);
            }
            else
            {
                using RegistryKey target = CreateTargetKey(path, globally);
                RestoreSnapshot(target, location.Snapshot);
            }
            removedCopies.Remove(location.Identity);
        }

        internal static bool IsInRegistry(string path) => Exists(path);

        private static bool Exists(string path)
        {
            using RegistryKey key = Registry.ClassesRoot.OpenSubKey(path);
            return key != null && !HasValue(key, "LegacyDisable");
        }

        /// <summary>Copia de una entrada quitada del Registro, o null.</summary>
        internal static string GetRemovedCopy(MenuEntry entry) => IsRemoved(entry) ? removedCopies[entry.RegistryMetadata.Locations[0].Identity] : null;

        /// <summary>Prepara una entrada de «Entradas quitadas» para volver al menú. No cambia nada en el Registro hasta guardarla.</summary>
        internal static RegistryMenuEntry ReadRemoved(RemovedMenuEntry removed)
        {
            if (!removed.IsDisabled && Exists(removed.Path)) throw new InvalidOperationException("Ya hay otra entrada en su lugar. Quítala antes de recuperar esta.");
            RegistryMenuEntry entry = ReadCopy(removed);
            removedCopies[entry.RegistryMetadata.Locations[0].Identity] = removed.Id;
            return entry;
        }

        /// <summary>Lee una entrada de «Entradas quitadas», por ejemplo para copiarla a otro menú.</summary>
        internal static RegistryMenuEntry ReadCopy(RemovedMenuEntry removed)
        {
            using RegistryKey key = removed.IsDisabled ? Registry.ClassesRoot.OpenSubKey(removed.Path) : RemovedEntryStore.OpenCopy(removed.Id);
            if (key == null) throw new InvalidOperationException("No se encuentra la copia de esta entrada.");
            int separator = removed.Path.LastIndexOf('\\');
            string scope = removed.Path.Substring(0, separator), keyName = removed.Path.Substring(separator + 1);
            RegistryMenuEntry entry = ReadEntry(key, keyName, removed.Path, new List<MenuEntryRegistryLocation>());
            AddLocation(entry, key, scope, keyName, HasValue(key, "Extended"));
            MenuEntryRegistryLocation location = entry.RegistryMetadata.Locations[0];
            location.HasCurrentUser |= !removed.IsMachine;
            location.HasLocalMachine |= removed.IsMachine;
            location.Source = GetSource(location.HasCurrentUser, location.HasLocalMachine);
            foreach (RegistryMenuEntry item in entry.Children.OfType<RegistryMenuEntry>().Prepend(entry)) item.isStoredCopy = !removed.IsDisabled;
            return entry;
        }

        /// <summary>Menú del que es el elemento con esta ruta, o null si es del primer nivel.</summary>
        internal static string GetParentIdentity(string path)
        {
            string menu = GetMenuPath(path.Substring(0, path.LastIndexOf('\\')));
            return menu == null ? null : @"HKEY_CLASSES_ROOT\" + menu;
        }

        /// <summary>Nombre del menú que contiene la entrada de esta ruta, o null si es del primer nivel.</summary>
        internal static string GetParentName(string path)
        {
            string menu = GetMenuPath(path.Substring(0, path.LastIndexOf('\\')));
            if (menu == null) return null;
            using RegistryKey key = Registry.ClassesRoot.OpenSubKey(menu);
            return key == null ? "un menú quitado" : ShellDisplayResolver.ResolveName(GetRawDisplayName(key), menu.Substring(menu.LastIndexOf('\\') + 1));
        }

        /// <summary>Ámbito del menú de primer nivel del que cuelga esta ruta.</summary>
        internal static string GetRootScope(string path) => path.Substring(0, path.IndexOf(@"\shell\", StringComparison.OrdinalIgnoreCase) + 6);

        /// <summary>Menú en el que salen las entradas de un ámbito.</summary>
        internal static CopyDestination GetDestination(string scope)
        {
            if (scope.StartsWith(ExtensionScopePrefix, StringComparison.OrdinalIgnoreCase)) return new CopyDestination(null, false, MenuEditorMode.File, false, scope.Split('\\')[1]);
            if (scope.Equals(DesktopScope, StringComparison.OrdinalIgnoreCase)) return new CopyDestination(null, false, MenuEditorMode.Background, true);
            return new CopyDestination(null, false, GetScopes(MenuEditorMode.Folder).Contains(scope, StringComparer.OrdinalIgnoreCase) ? MenuEditorMode.Folder
                : scope.StartsWith(@"Directory\Background", StringComparison.OrdinalIgnoreCase) ? MenuEditorMode.Background : MenuEditorMode.File);
        }

        /// <summary>Indica si el Registro sigue como ShellEd lo leyó o lo guardó.</summary>
        internal static bool IsUpToDate(IDictionary<MenuEditorMode, ObservableCollection<MenuEntry>> entriesByMode, string specificScope)
        {
            return entriesByMode.All(item => HasSameEntries(item.Value, Read(item.Key, specificScope)));
        }

        private static bool HasSameEntries(IList<MenuEntry> entries, IList<MenuEntry> saved)
        {
            return entries.Count == saved.Count && entries.Zip(saved).All(pair => pair.First.RegistryMetadata is { } known
                && known.Locations[0].Identity.Equals(pair.Second.RegistryMetadata.Locations[0].Identity, StringComparison.OrdinalIgnoreCase)
                && HasSameData(known.Locations[0], pair.Second.RegistryMetadata.Locations[0]) && HasSameEntries(pair.First.Children, pair.Second.Children));
        }

        private static bool HasSameData(MenuEntryRegistryLocation first, MenuEntryRegistryLocation second)
        {
            return first.IsExtended == second.IsExtended && first.OriginalKind == second.OriginalKind
                && HasSameText(first.OriginalName, second.OriginalName) && HasSameText(first.OriginalIcon, second.OriginalIcon)
                && HasSameText(first.OriginalCommandLine, second.OriginalCommandLine);
        }

        /// <summary>Indica si otro programa ha cambiado en el Registro lo que se va a guardar o quitar.</summary>
        internal static bool HasExternalChanges(MenuEntry entry, bool isRemoval)
        {
            MenuEntryRegistryLocation location = entry.RegistryMetadata?.Locations.FirstOrDefault();
            if (location == null) return false;
            string path = location.ScopePath + "\\" + location.KeyName;
            if (IsRemoved(entry)) return RemovedEntryStore.Find(removedCopies[location.Identity])?.IsDisabled != true && Exists(path);

            using RegistryKey key = Registry.ClassesRoot.OpenSubKey(path);
            if (key == null) return false;
            MenuEntryRegistryLocation current = CreateLocation(location.ScopePath, location.KeyName, HasValue(key, "Extended"), key);
            return !HasSameData(current, location)
                || (isRemoval && !current.OriginalChildren.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(location.OriginalChildren));
        }

        /// <summary>
        /// Vuelve a leer lo guardado sin sustituir las entradas, porque el historial las sigue usando. Lo que no tenga
        /// cambios pendientes toma los valores que han quedado en el Registro.
        /// </summary>
        /// <param name="updatesOrder">También el orden. Con algo pendiente no se puede: se perdería.</param>
        internal static void Synchronize(IDictionary<MenuEditorMode, ObservableCollection<MenuEntry>> entriesByMode, string specificScope, bool updatesOrder)
        {
            var current = new Dictionary<string, MenuEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (MenuEditorMode mode in entriesByMode.Keys)
            {
                foreach (MenuEntry entry in Descendants(Read(mode, specificScope))) current.TryAdd(entry.RegistryMetadata.Locations[0].Identity, entry);
            }

            foreach (MenuEntry entry in entriesByMode.Values.SelectMany(Descendants).Distinct().Where(entry => entry.RegistryMetadata != null).ToList())
            {
                if (!current.TryGetValue(entry.RegistryMetadata.Locations[0].Identity, out MenuEntry saved)) continue;
                bool isPending = HasOwnChanges(entry);
                entry.RegistryMetadata.Locations[0] = saved.RegistryMetadata.Locations[0].Clone();
                if (isPending) continue;
                entry.Name = saved.Name;
                entry.Icon = saved.Icon;
                if (entry.IsMenu) continue;
                entry.Executable = saved.Executable;
                entry.Parameters = saved.Parameters;
            }

            if (!updatesOrder) return;
            foreach (MenuEditorMode mode in entriesByMode.Keys)
            {
                IList<MenuEntry> saved = Read(mode, specificScope);
                ApplySavedOrder(entriesByMode[mode], saved);
                foreach (MenuEntry menu in entriesByMode[mode].Where(entry => entry.IsMenu))
                {
                    if (FindTwin(saved, menu) is { } twin) ApplySavedOrder(menu.Children, twin.Children);
                }
            }
            RememberLocations(entriesByMode);
        }

        private static void ApplySavedOrder(ObservableCollection<MenuEntry> entries, IList<MenuEntry> saved)
        {
            List<MenuEntry> order = saved.Select(twin => FindTwin(entries, twin)).Where(entry => entry != null).ToList();
            if (order.Count == entries.Count && !order.SequenceEqual(entries)) MenuEntryOrdering.ApplyOrder(entries, order);
        }

        private static MenuEntry FindTwin(IEnumerable<MenuEntry> entries, MenuEntry entry)
        {
            string identity = entry.RegistryMetadata?.Locations[0].Identity;
            return entries.FirstOrDefault(item => string.Equals(item.RegistryMetadata?.Locations[0].Identity, identity, StringComparison.OrdinalIgnoreCase));
        }
    }
}
