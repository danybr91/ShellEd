using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ShellEd
{
    /// <summary>Lee y guarda las entradas de menú configuradas en el Registro de Windows.</summary>
    public sealed partial class RegistryMenuEntry
    {
        private const string ClassesPath = @"Software\Classes\";
        private const string OwnedValue = "ShellEdOwned";
        private const string SubmenuReferenceValue = "ExtendedSubCommandsKey";
        private const string EmptyMenuValue = "ShellEdEmptyMenu";
        internal const string UnsavedMenuMessage = "Antes hay que guardar el menú que lo contiene.";
        private const string HiddenVerbValue = "ProgrammaticAccessOnly";
        internal const string DesktopScope = @"DesktopBackground\shell";
        internal const string ExtensionScopePrefix = @"SystemFileAssociations\";
        private static readonly Dictionary<MenuEditorMode, List<MenuEntryRegistryLocation>> loadedLocations =
            new Dictionary<MenuEditorMode, List<MenuEntryRegistryLocation>>();

        /// <summary>Lee un menú. Del ámbito específico solo carga las entradas creadas con ShellEd.</summary>
        public static IList<MenuEntry> Load(MenuEditorMode mode, string specificScope = null)
        {
            List<MenuEntryRegistryLocation> locations = new List<MenuEntryRegistryLocation>();
            IList<MenuEntry> entries = Read(mode, specificScope, locations);
            loadedLocations[mode] = locations;
            return entries;
        }

        /// <summary>Lee un menú solo para consultarlo.</summary>
        internal static IList<MenuEntry> Read(MenuEditorMode mode, string specificScope)
        {
            return Read(mode, specificScope, new List<MenuEntryRegistryLocation>());
        }

        private static IList<MenuEntry> Read(MenuEditorMode mode, string specificScope, IList<MenuEntryRegistryLocation> locations)
        {
            List<MenuEntry> entries = new List<MenuEntry>();
            foreach (string scope in GetScopes(mode))
            {
                using (RegistryKey verbs = Registry.ClassesRoot.OpenSubKey(scope))
                {
                    ReadEntries(verbs, scope, mode == MenuEditorMode.Extended, entries, locations);
                }
            }

            if (specificScope != null && IncludesSpecificScope(mode, specificScope))
            {
                using RegistryKey verbs = Registry.ClassesRoot.OpenSubKey(specificScope);
                ReadEntries(verbs, specificScope, mode == MenuEditorMode.Extended, entries, locations, true);
            }

            return entries;
        }

        /// <summary>
        /// Guarda estos elementos y el orden. Si uno falla, anota su error y sigue con los demás. Nunca quita entradas: de
        /// eso se encarga <see cref="Remove"/>.
        /// </summary>
        /// <returns>Si ha cambiado el orden.</returns>
        internal static bool Save(IDictionary<MenuEditorMode, ObservableCollection<MenuEntry>> entriesByMode,
            ICollection<MenuEntry> elements, bool saveGlobally, IDictionary<MenuEntry, string> errors)
        {
            // Una entrada de archivos y carpetas está en los dos menús.
            HashSet<MenuEntry> reviewed = new HashSet<MenuEntry>();
            foreach (MenuEditorMode mode in Enum.GetValues(typeof(MenuEditorMode)))
            {
                foreach (MenuEntry entry in entriesByMode[mode].Where(reviewed.Add).ToList())
                {
                    SaveWithChildren(entry, GetScopes(mode)[0], elements, saveGlobally, errors);
                }
            }

            bool orderChanged = SaveStaticVerbOrder(entriesByMode);
            orderChanged |= SaveSubmenuOrder(entriesByMode);
            RememberLocations(entriesByMode);
            return orderChanged;
        }

        private static void RememberLocations(IDictionary<MenuEditorMode, ObservableCollection<MenuEntry>> entriesByMode)
        {
            foreach (MenuEditorMode mode in entriesByMode.Keys) loadedLocations[mode] = CollectLocations(entriesByMode[mode]);
        }

        /// <summary>
        /// Lee todos los menús. Una entrada de archivos y carpetas es la misma en los dos, para que un cambio en uno se vea
        /// en el otro.
        /// </summary>
        internal static Dictionary<MenuEditorMode, ObservableCollection<MenuEntry>> LoadAll(string specificScope)
        {
            var result = new Dictionary<MenuEditorMode, ObservableCollection<MenuEntry>>();
            var shared = new Dictionary<string, MenuEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (MenuEditorMode mode in Enum.GetValues(typeof(MenuEditorMode)))
            {
                result[mode] = new ObservableCollection<MenuEntry>(Load(mode, specificScope).Select(entry =>
                {
                    string identity = entry.RegistryMetadata.Locations[0].Identity;
                    return shared.TryAdd(identity, entry) ? entry : shared[identity];
                }));
            }
            return result;
        }

        /// <summary>Cambia las entradas de una extensión, o las del Escritorio, por las de otra.</summary>
        /// <param name="known">Entradas de ese ámbito que ya se habían leído, o null para leerlas.</param>
        internal static void SwitchSpecificEntries(IDictionary<MenuEditorMode, ObservableCollection<MenuEntry>> entriesByMode, string previous,
            string next, IReadOnlyDictionary<MenuEditorMode, List<MenuEntry>> known)
        {
            foreach (MenuEditorMode mode in entriesByMode.Keys)
            {
                ObservableCollection<MenuEntry> entries = entriesByMode[mode];
                foreach (MenuEntry entry in entries.Where(entry => HasScope(entry, previous)).ToList()) entries.Remove(entry);
                IEnumerable<MenuEntry> added = next == null ? Enumerable.Empty<MenuEntry>()
                    : known != null ? known[mode] : Read(mode, next).Where(entry => HasScope(entry, next));
                foreach (MenuEntry entry in added.ToList()) entries.Add(entry);
            }
            RememberLocations(entriesByMode);
        }

        internal static bool HasScope(MenuEntry entry, string scope) => scope != null
            && string.Equals(entry.RegistryMetadata?.Locations[0].ScopePath ?? entry.NewEntryScope, scope, StringComparison.OrdinalIgnoreCase);

        private static void SaveWithChildren(MenuEntry entry, string targetScope, ICollection<MenuEntry> elements, bool saveGlobally,
            IDictionary<MenuEntry, string> errors)
        {
            List<MenuEntry> children = entry.Children.Where(elements.Contains).ToList();
            try
            {
                // Un elemento no se puede guardar sin el menú que lo contiene.
                if (elements.Contains(entry) || (entry.RegistryMetadata == null && children.Count > 0))
                {
                    SaveEntry(entry, targetScope, saveGlobally);
                }
            }
            catch (Exception error)
            {
                errors[entry] = error.Message;
                if (entry.RegistryMetadata == null)
                {
                    foreach (MenuEntry child in children) errors[child] = UnsavedMenuMessage;
                    return;
                }
            }

            foreach (MenuEntry child in children)
            {
                try
                {
                    SaveChild(entry, child, saveGlobally);
                }
                catch (Exception error)
                {
                    errors[child] = error.Message;
                }
            }
        }

        /// <summary>
        /// Quita del Registro una entrada guardada y conserva una copia, que se usa si después vuelve al menú.
        /// </summary>
        public static void Remove(MenuEntry entry, bool globally)
        {
            foreach (MenuEntryRegistryLocation location in entry.RegistryMetadata.Locations)
            {
                removedCopies[location.Identity] = RemovedEntryStore.Remove(location, globally);
                foreach (List<MenuEntryRegistryLocation> loaded in loadedLocations.Values)
                {
                    loaded.RemoveAll(item => item.Identity.Equals(location.Identity, StringComparison.OrdinalIgnoreCase)
                        || item.Identity.StartsWith(location.Identity + "\\", StringComparison.OrdinalIgnoreCase));
                }
                UpdateEmptyMark(location.ScopePath, globally);
            }
        }

        private static bool IncludesSpecificScope(MenuEditorMode mode, string scope)
        {
            return mode == MenuEditorMode.Extended
                || (mode == MenuEditorMode.File && scope.StartsWith(ExtensionScopePrefix, StringComparison.OrdinalIgnoreCase))
                || (mode == MenuEditorMode.Background && scope.Equals(DesktopScope, StringComparison.OrdinalIgnoreCase));
        }

        private static string[] GetScopes(MenuEditorMode mode)
        {
            switch (mode)
            {
                case MenuEditorMode.File:
                    return new[] { @"*\shell", @"AllFileSystemObjects\shell" };
                case MenuEditorMode.Folder:
                    return new[] { @"Directory\shell", @"Folder\shell", @"AllFileSystemObjects\shell" };
                case MenuEditorMode.Background:
                    return new[] { @"Directory\Background\shell" };
                default:
                    return new[] { @"*\shell", @"Directory\shell", @"Folder\shell", @"AllFileSystemObjects\shell", @"Directory\Background\shell" };
            }
        }

        private static void ReadEntries(RegistryKey verbs, string scope, bool? extendedOnly,
            IList<MenuEntry> entries, IList<MenuEntryRegistryLocation> locations, bool ownedOnly = false)
        {
            if (verbs == null)
            {
                return;
            }

            foreach (string keyName in StaticVerbOrdering.OrderNames(verbs.GetSubKeyNames(), verbs.GetValue("") as string))
            {
                using (RegistryKey key = verbs.OpenSubKey(keyName))
                {
                    if (key == null || HasValue(key, "LegacyDisable") || !HasEditableCommand(key)
                        || (ownedOnly && key.GetValue(OwnedValue) is not 1))
                    {
                        continue;
                    }

                    // Los submenús dentro de otro no se admiten: quedan entre los elementos que ShellEd conserva sin mostrar.
                    bool inSubmenu = !extendedOnly.HasValue;
                    if (inSubmenu && (HasSubmenu(key) || HasValue(key, "SubCommands") || HasValue(key, SubmenuReferenceValue)))
                    {
                        continue;
                    }

                    bool isExtended = HasValue(key, "Extended");
                    if (extendedOnly.HasValue && isExtended != extendedOnly.Value)
                    {
                        continue;
                    }

                    string entryPath = scope + "\\" + keyName;
                    RegistryMenuEntry entry = ReadEntry(key, keyName, entryPath, locations);
                    AddLocation(entry, key, scope, keyName, isExtended);
                    entries.Add(entry);
                    locations.Add(entry.RegistryMetadata.Locations[0]);
                }
            }
        }

        private static void AddLocation(RegistryMenuEntry entry, RegistryKey key, string scope, string keyName, bool isExtended)
        {
            MenuEntryRegistryLocation location = CreateLocation(scope, keyName, isExtended, key);
            using (RegistryKey children = OpenChildren(key))
            {
                location.ReadOnlyChildren = location.OriginalChildren.Except(entry.Children.Select(child => child.RegistryMetadata.Locations[0].KeyName),
                    StringComparer.OrdinalIgnoreCase).Where(name =>
                    {
                        using RegistryKey child = children.OpenSubKey(name);
                        return child != null && !HasValue(child, "LegacyDisable");
                    }).ToList();
            }
            entry.IsExtended = isExtended;
            entry.HasSubCommands = HasValue(key, "SubCommands");
            entry.RegistryMetadata = new MenuEntryRegistryMetadata();
            entry.RegistryMetadata.Locations.Add(location);
        }

        private static RegistryKey OpenChildren(RegistryKey key) => key.OpenSubKey(@"ExtendedSubCommandsKey\Shell") ?? key.OpenSubKey("shell");

        private static RegistryMenuEntry ReadEntry(RegistryKey key, string keyName, string entryPath,
            IList<MenuEntryRegistryLocation> locations)
        {
            string rawName = GetRawDisplayName(key);
            RegistryMenuEntry entry = new RegistryMenuEntry
            {
                Name = ShellDisplayResolver.ResolveName(rawName, keyName),
                Icon = Convert.ToString(key.GetValue("Icon")),
                Created = ReadCreated(key, keyName),
                Kind = MenuEntryKind.Command
            };

            string childPath = @"ExtendedSubCommandsKey\Shell";
            RegistryKey children = key.OpenSubKey(childPath);
            if (children == null)
            {
                childPath = "shell";
                children = key.OpenSubKey(childPath);
            }

            using (children)
            {
                if (children != null)
                {
                    entry.Kind = MenuEntryKind.Menu;
                    string actualChildScope = entryPath + "\\" + childPath;
                    ReadEntries(children, actualChildScope, null, entry.Children, locations);
                }
                else
                {
                    // Sin expandir las variables, para que al guardar no parezca que el comando ha cambiado.
                    ParseCommand(ReadCommandLine(key), entry);
                }
            }

            ShellDisplayResolver.LoadIconAsync(entry);
            return entry;
        }

        private static string GetRawDisplayName(RegistryKey key)
        {
            string muiVerb = Convert.ToString(key.GetValue("MUIVerb"));
            if (!String.IsNullOrWhiteSpace(muiVerb))
            {
                return muiVerb;
            }

            string defaultName = Convert.ToString(key.GetValue(""));
            return String.IsNullOrWhiteSpace(defaultName) ? null : defaultName;
        }

        private static MenuEntryRegistryLocation CreateLocation(string scope, string keyName, bool isExtended, RegistryKey mergedKey)
        {
            string relativePath = scope + "\\" + keyName;
            using (RegistryKey currentUser = Registry.CurrentUser.OpenSubKey(ClassesPath + relativePath))
            using (RegistryKey localMachine = Registry.LocalMachine.OpenSubKey(ClassesPath + relativePath))
            {
                return new MenuEntryRegistryLocation
                {
                    RegistryRoot = "HKEY_CLASSES_ROOT",
                    ScopePath = scope,
                    KeyName = keyName,
                    Source = currentUser != null && localMachine != null ? MenuEntryRegistrySource.Merged
                        : currentUser != null ? MenuEntryRegistrySource.CurrentUser : MenuEntryRegistrySource.LocalMachine,
                    HasCurrentUser = currentUser != null,
                    HasLocalMachine = localMachine != null,
                    IsExtended = isExtended,
                    IsLegacyShellEd = Convert.ToInt32(mergedKey.GetValue(OwnedValue, 0)) == 1,
                    OriginalKind = HasSubmenu(mergedKey) ? MenuEntryKind.Menu : MenuEntryKind.Command,
                    OriginalName = GetRawDisplayName(mergedKey),
                    ResolvedOriginalName = ShellDisplayResolver.ResolveName(GetRawDisplayName(mergedKey), keyName),
                    OriginalExecutable = ReadCommandPart(mergedKey, true),
                    OriginalParameters = ReadCommandPart(mergedKey, false),
                    OriginalCommandLine = ReadCommandLine(mergedKey),
                    OriginalIcon = Convert.ToString(mergedKey.GetValue("Icon")),
                    OriginalChildren = GetChildNames(mergedKey),
                    Snapshot = SnapshotKey(mergedKey)
                };
            }
        }

        private static bool HasEditableCommand(RegistryKey key)
        {
            if (HasValue(key, "ExplorerCommandHandler"))
            {
                return false;
            }

            using var dropTarget = key.OpenSubKey("DropTarget");
            if (dropTarget != null)
            {
                return false;
            }

            if (HasSubmenu(key) || HasValue(key, "SubCommands"))
            {
                return true;
            }

            using var command = key.OpenSubKey("command");
            return command != null && !HasValue(command, "DelegateExecute")
                && command.GetValue("", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string value
                && !string.IsNullOrWhiteSpace(value);
        }

        private static bool HasSubmenu(RegistryKey key)
        {
            using (RegistryKey children = OpenChildren(key))
            {
                return children != null;
            }
        }

        private static string ReadCommandPart(RegistryKey key, bool executable)
        {
            MenuEntry entry = new RegistryMenuEntry();
            ParseCommand(ReadCommandLine(key), entry);
            return executable ? entry.Executable : entry.Parameters;
        }

        private static string ReadCommandLine(RegistryKey key)
        {
            using (RegistryKey command = key.OpenSubKey("command"))
            {
                return Convert.ToString(command?.GetValue("", null,
                    RegistryValueOptions.DoNotExpandEnvironmentNames));
            }
        }

        private static List<string> GetChildNames(RegistryKey key)
        {
            using (RegistryKey children = OpenChildren(key))
            {
                return children == null ? new List<string>() : children.GetSubKeyNames().ToList();
            }
        }

        internal static MenuRegistryKeySnapshot SnapshotKey(RegistryKey key)
        {
            MenuRegistryKeySnapshot snapshot = new MenuRegistryKeySnapshot();
            foreach (string valueName in key.GetValueNames())
            {
                snapshot.Values[valueName] = new MenuRegistryValueSnapshot
                {
                    Value = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames),
                    Kind = key.GetValueKind(valueName)
                };
            }

            foreach (string subKeyName in key.GetSubKeyNames())
            {
                using (RegistryKey subKey = key.OpenSubKey(subKeyName))
                {
                    if (subKey != null)
                    {
                        snapshot.SubKeys[subKeyName] = SnapshotKey(subKey);
                    }
                }
            }

            return snapshot;
        }

        /// <summary>Guarda los datos propios de la entrada, sin los de los elementos que contenga.</summary>
        private static void SaveEntry(MenuEntry entry, string targetScope, bool saveGlobally)
        {
            MenuEntryRegistryLocation location = entry.RegistryMetadata?.Locations.FirstOrDefault();
            string scope = location?.ScopePath ?? entry.NewEntryScope ?? targetScope;
            // Windows ordena los submenús por el nombre de la clave: las nuevas siguen el orden en que se guardan.
            string keyName = location?.KeyName ?? CreateKeyName();
            try
            {
                if (IsRemoved(entry)) RestoreRemoved(location, saveGlobally);
                if (location != null && entry is RegistryMenuEntry { PendingScope: not null } moved)
                {
                    moved.MoveToPendingScope();
                    scope = location.ScopePath;
                    keyName = location.KeyName;
                }
                WriteEntry(entry, location, scope, keyName, saveGlobally);
            }
            catch when (location == null)
            {
                // Que no quede en el menú una entrada a medias.
                entry.RegistryMetadata = null;
                (saveGlobally ? Registry.LocalMachine : Registry.CurrentUser).DeleteSubKeyTree(ClassesPath + scope + "\\" + keyName, false);
                throw;
            }
        }

        private static void SaveChild(MenuEntry menu, MenuEntry child, bool saveGlobally)
        {
            MenuEntryRegistryLocation location = menu.RegistryMetadata.Locations[0];
            string menuPath = location.ScopePath + "\\" + location.KeyName;
            using (RegistryKey current = Registry.ClassesRoot.OpenSubKey(menuPath))
            {
                if (current == null) throw new InvalidOperationException("Su menú ya no existe. Pulsa «Refrescar» para volver a leerlo.");
            }

            bool menuExists = TargetKeyExists(menuPath, saveGlobally);
            string childrenPath;
            using (RegistryKey key = CreateTargetKey(menuPath, saveGlobally))
            {
                if (!menuExists && location.Snapshot != null) RestoreSnapshot(key, location.Snapshot);
                string childPath = GetChildKeyPath(key);
                key.CreateSubKey(childPath).Dispose();
                WriteSubmenuReference(key, menuPath, childPath);
                childrenPath = menuPath + "\\" + childPath;
            }

            try
            {
                SaveEntry(child, childrenPath, saveGlobally);
            }
            finally
            {
                UpdateEmptyMark(childrenPath, saveGlobally);
                MarkSource(location, saveGlobally);
            }
        }

        private static void MarkSource(MenuEntryRegistryLocation location, bool saveGlobally)
        {
            if (saveGlobally) location.HasLocalMachine = true;
            else location.HasCurrentUser = true;
            location.Source = GetSource(location.HasCurrentUser, location.HasLocalMachine);
        }

        private static void WriteEntry(MenuEntry entry, MenuEntryRegistryLocation location, string scope, string keyName, bool saveGlobally)
        {
            bool isNew = location == null;
            // Una copia parte de los valores de su original y solo escribe lo que cambia.
            MenuEntryRegistryLocation source = location ?? (entry as RegistryMenuEntry)?.CopiedFrom;
            string relativePath = scope + "\\" + keyName;
            string savedCommandLine = null;
            string childrenPath = null;
            bool nameChanged = source == null || !String.Equals(entry.Name, source.ResolvedOriginalName, StringComparison.Ordinal);
            bool iconChanged = source == null || !HasSameText(entry.Icon, source.OriginalIcon);
            bool extendedChanged = source == null || entry.IsExtended != source.IsExtended;
            bool kindChanged = source == null || entry.Kind != source.OriginalKind;
            bool commandChanged = source == null
                || !String.Equals(entry.Executable, source.OriginalExecutable, StringComparison.Ordinal)
                || !String.Equals(entry.Parameters, source.OriginalParameters, StringComparison.Ordinal);

            if (!isNew && !HasEntryChanges(entry, location))
            {
                return;
            }

            if (!isNew)
            {
                using var current = Registry.ClassesRoot.OpenSubKey(relativePath);
                if (current == null || !HasEditableCommand(current))
                {
                    throw new InvalidOperationException("La entrada ya no tiene un comando editable. Pulsa «Refrescar» para volver a leerla.");
                }
            }

            bool targetKeyExists = TargetKeyExists(relativePath, saveGlobally);
            using (RegistryKey key = CreateTargetKey(relativePath, saveGlobally))
            {
                if (!targetKeyExists && location?.Snapshot != null)
                {
                    RestoreSnapshot(key, location.Snapshot);
                }
                else if (isNew && source != null)
                {
                    RestoreCopySource(key, source, relativePath);
                }

                key.DeleteValue("LegacyDisable", false);
                if (isNew)
                {
                    key.SetValue(OwnedValue, 1, RegistryValueKind.DWord);
                    if (entry.Created == null) key.DeleteValue(CreatedValue, false);
                    else key.SetValue(CreatedValue, AddedEntry.FormatDate(entry.Created), RegistryValueKind.String);
                }
                if (nameChanged)
                {
                    WriteDisplayName(key, entry.Name, source, entry.Kind);
                }

                if (iconChanged)
                {
                    WriteIcon(key, entry.Icon);
                }

                if (extendedChanged)
                {
                    key.DeleteValue("Extended", false);
                    if (entry.IsExtended)
                    {
                        key.SetValue("Extended", String.Empty, RegistryValueKind.String);
                    }
                }

                if (entry.Kind == MenuEntryKind.Menu && (isNew || kindChanged))
                {
                    if (kindChanged)
                    {
                        key.DeleteSubKeyTree("command", false);
                    }
                    string childPath = GetChildKeyPath(key);
                    key.CreateSubKey(childPath).Dispose();
                    WriteSubmenuReference(key, relativePath, childPath);
                    childrenPath = relativePath + "\\" + childPath;
                }
                else if (entry.Kind == MenuEntryKind.Command && (kindChanged || commandChanged)
                    && !String.IsNullOrWhiteSpace(entry.Executable))
                {
                    if (kindChanged)
                    {
                        key.DeleteSubKeyTree(@"ExtendedSubCommandsKey\Shell", false);
                        key.DeleteSubKeyTree("shell", false);
                        key.DeleteValue(SubmenuReferenceValue, false);
                    }
                    using (RegistryKey command = key.CreateSubKey("command"))
                    {
                        savedCommandLine = CommandPreviewService.BuildCommandLine(entry);
                        command.SetValue("", savedCommandLine, GetCommandValueKind(source));
                    }
                }

                if (location == null)
                {
                    location = new MenuEntryRegistryLocation
                    {
                        RegistryRoot = "HKEY_CLASSES_ROOT",
                        ScopePath = scope,
                        KeyName = keyName,
                        Source = saveGlobally ? MenuEntryRegistrySource.LocalMachine : MenuEntryRegistrySource.CurrentUser,
                        HasCurrentUser = !saveGlobally,
                        HasLocalMachine = saveGlobally,
                        IsExtended = entry.IsExtended,
                        IsLegacyShellEd = isNew,
                        OriginalKind = entry.Kind,
                        OriginalChildren = source?.OriginalChildren
                    };
                    entry.RegistryMetadata = new MenuEntryRegistryMetadata();
                    entry.RegistryMetadata.Locations.Add(location);
                }
                else
                {
                    MarkSource(location, saveGlobally);
                    location.IsExtended = entry.IsExtended;
                }

                if (childrenPath != null) UpdateEmptyMark(childrenPath, saveGlobally);
                location.Snapshot = SnapshotKey(key);
                location.OriginalKind = entry.Kind;
                location.OriginalName = entry.Name;
                location.ResolvedOriginalName = entry.Name;
                location.OriginalIcon = entry.Icon;
                location.OriginalExecutable = entry.Executable;
                location.OriginalParameters = entry.Parameters;
                location.OriginalChildren ??= new List<string>();
                if (entry.Kind == MenuEntryKind.Command)
                {
                    location.OriginalCommandLine = savedCommandLine ?? source?.OriginalCommandLine;
                }
            }
        }

        /// <summary>
        /// Oculta un menú mientras está vacío, con el valor de Windows para los verbos que no salen en el menú. La marca
        /// distingue los que ha ocultado ShellEd (1) de los que ya lo estaban (2).
        /// </summary>
        private static void WriteEmptyMark(RegistryKey key, bool isEmpty)
        {
            object mark = key.GetValue(EmptyMenuValue);
            if (isEmpty == (mark != null)) return;
            if (isEmpty)
            {
                bool isHidden = HasValue(key, HiddenVerbValue);
                key.SetValue(EmptyMenuValue, isHidden ? 2 : 1, RegistryValueKind.DWord);
                if (!isHidden) key.SetValue(HiddenVerbValue, String.Empty, RegistryValueKind.String);
                return;
            }

            key.DeleteValue(EmptyMenuValue, false);
            if (mark is 1) key.DeleteValue(HiddenVerbValue, false);
        }

        /// <summary>Muestra u oculta el menú que contiene estos elementos, según quede alguno. Los del primer nivel no tienen.</summary>
        internal static void UpdateEmptyMark(string childrenPath, bool globally)
        {
            string menuPath = GetMenuPath(childrenPath);
            if (menuPath == null) return;
            bool isEmpty;
            using (RegistryKey menu = Registry.ClassesRoot.OpenSubKey(menuPath))
            {
                if (menu == null) return;
                using RegistryKey children = Registry.ClassesRoot.OpenSubKey(childrenPath);
                isEmpty = children == null || !children.GetSubKeyNames().Any(name =>
                {
                    using RegistryKey child = children.OpenSubKey(name);
                    return child != null && !HasValue(child, "LegacyDisable");
                });
                if (isEmpty == HasValue(menu, EmptyMenuValue)) return;
            }

            using RegistryKey target = CreateTargetKey(menuPath, globally);
            WriteEmptyMark(target, isEmpty);
        }

        private static string GetMenuPath(string childrenPath)
        {
            foreach (string suffix in new[] { @"\ExtendedSubCommandsKey\Shell", @"\shell" })
            {
                if (!childrenPath.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                string menu = childrenPath.Substring(0, childrenPath.Length - suffix.Length);
                return menu.Contains(@"\shell\", StringComparison.OrdinalIgnoreCase) ? menu : null;
            }
            return null;
        }

        private static RegistryValueKind GetCommandValueKind(MenuEntryRegistryLocation location)
        {
            if (location?.Snapshot?.SubKeys.TryGetValue("command", out MenuRegistryKeySnapshot commandKey) == true
                && commandKey.Values.TryGetValue("", out MenuRegistryValueSnapshot commandValue))
            {
                return commandValue.Kind;
            }

            return RegistryValueKind.String;
        }

        private static string GetChildKeyPath(RegistryKey key)
        {
            using (RegistryKey extended = key.OpenSubKey(@"ExtendedSubCommandsKey\Shell"))
            using (RegistryKey legacy = key.OpenSubKey("shell"))
            {
                return extended != null || legacy == null ? @"ExtendedSubCommandsKey\Shell" : "shell";
            }
        }

        /// <summary>Indica a Windows dónde está el contenido del menú; sin este valor no lo despliega.</summary>
        private static void WriteSubmenuReference(RegistryKey key, string relativePath, string childPath)
        {
            using RegistryKey merged = Registry.ClassesRoot.OpenSubKey(relativePath);
            if (merged != null && (HasValue(merged, "SubCommands") || HasValue(merged, SubmenuReferenceValue)))
            {
                return;
            }

            string parentPath = childPath == "shell" ? relativePath : relativePath + "\\" + SubmenuReferenceValue;
            key.SetValue(SubmenuReferenceValue, parentPath, RegistryValueKind.String);
        }

        private static void WriteDisplayName(RegistryKey key, string name, MenuEntryRegistryLocation location, MenuEntryKind kind)
        {
            if (location != null && String.Equals(name, location.ResolvedOriginalName, StringComparison.Ordinal))
            {
                return;
            }

            bool usedMuiVerb = location?.Snapshot?.Values.ContainsKey("MUIVerb") == true
                || (location == null && kind == MenuEntryKind.Menu);
            string valueName = usedMuiVerb ? "MUIVerb" : "";
            key.SetValue(valueName, name ?? String.Empty, RegistryValueKind.String);
        }

        private static void WriteIcon(RegistryKey key, string icon)
        {
            if (String.IsNullOrWhiteSpace(icon))
            {
                key.DeleteValue("Icon", false);
            }
            else
            {
                key.SetValue("Icon", icon, RegistryValueKind.String);
            }
        }

        internal static void RestoreSnapshot(RegistryKey key, MenuRegistryKeySnapshot snapshot)
        {
            foreach (KeyValuePair<string, MenuRegistryValueSnapshot> value in snapshot.Values)
            {
                key.SetValue(value.Key, value.Value.Value, value.Value.Kind);
            }

            foreach (KeyValuePair<string, MenuRegistryKeySnapshot> child in snapshot.SubKeys)
            {
                using (RegistryKey childKey = key.CreateSubKey(child.Key))
                {
                    RestoreSnapshot(childKey, child.Value);
                }
            }
        }

        public static bool HasPreviewChanges(MenuEntry entry)
        {
            MenuEntryRegistryLocation location = entry.RegistryMetadata?.Locations.FirstOrDefault();
            // Windows no devuelve los menús vacíos, porque están ocultos.
            return location == null || IsRemoved(entry) || entry.IsEmptyMenu || HasEntryChanges(entry, location) || HasChildChanges(entry, location);
        }

        /// <summary>Indica si tiene cambios sin guardar, sin contar los de los elementos que contenga.</summary>
        internal static bool HasOwnChanges(MenuEntry entry)
        {
            MenuEntryRegistryLocation location = entry.RegistryMetadata?.Locations.FirstOrDefault();
            return location == null || IsRemoved(entry) || HasEntryChanges(entry, location);
        }

        private static bool HasSameText(string first, string second) => String.Equals(first ?? String.Empty, second ?? String.Empty, StringComparison.Ordinal);

        private static bool HasEntryChanges(MenuEntry entry, MenuEntryRegistryLocation location)
        {
            bool hasChanged = (entry as RegistryMenuEntry)?.PendingScope != null
                || entry.IsExtended != location.IsExtended
                || entry.Kind != location.OriginalKind
                || !String.Equals(entry.Name, location.ResolvedOriginalName, StringComparison.Ordinal)
                || !HasSameText(entry.Icon, location.OriginalIcon);
            if (entry.Kind == MenuEntryKind.Command && location.OriginalKind == MenuEntryKind.Command)
            {
                hasChanged = hasChanged
                    || !String.Equals(entry.Executable, location.OriginalExecutable, StringComparison.Ordinal)
                    || !String.Equals(entry.Parameters, location.OriginalParameters, StringComparison.Ordinal);
            }

            return hasChanged;
        }

        private static bool HasChildChanges(MenuEntry entry, MenuEntryRegistryLocation location)
        {
            if (entry.Kind != MenuEntryKind.Menu)
            {
                return false;
            }

            foreach (MenuEntry child in entry.Children)
            {
                MenuEntryRegistryLocation childLocation = child.RegistryMetadata?.Locations.FirstOrDefault();
                if (childLocation == null || IsRemoved(child) || HasEntryChanges(child, childLocation) || HasChildChanges(child, childLocation))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TargetKeyExists(string relativePath, bool saveGlobally)
        {
            using (RegistryKey key = OpenTargetKey(relativePath, saveGlobally))
            {
                return key != null;
            }
        }

        private static RegistryKey OpenTargetKey(string relativePath, bool saveGlobally)
        {
            string path = ClassesPath + relativePath;
            return saveGlobally
                ? Registry.LocalMachine.OpenSubKey(path, false)
                : Registry.CurrentUser.OpenSubKey(path, false);
        }

        private static RegistryKey CreateTargetKey(string relativePath, bool saveGlobally)
        {
            string path = ClassesPath + relativePath;
            return saveGlobally
                ? Registry.LocalMachine.CreateSubKey(path)
                : Registry.CurrentUser.CreateSubKey(path);
        }

        private static MenuEntryRegistrySource GetSource(bool hasCurrentUser, bool hasLocalMachine)
        {
            if (hasCurrentUser && hasLocalMachine)
            {
                return MenuEntryRegistrySource.Merged;
            }

            if (hasLocalMachine)
            {
                return MenuEntryRegistrySource.LocalMachine;
            }

            return MenuEntryRegistrySource.CurrentUser;
        }

        private static List<MenuEntryRegistryLocation> CollectLocations(IEnumerable<MenuEntry> entries)
        {
            List<MenuEntryRegistryLocation> locations = new List<MenuEntryRegistryLocation>();
            foreach (MenuEntry entry in entries)
            {
                if (entry.RegistryMetadata != null)
                {
                    locations.AddRange(entry.RegistryMetadata.Locations.Select(location => location.Clone()));
                }

                locations.AddRange(CollectLocations(entry.Children));
            }

            return locations;
        }

        private static bool HasValue(RegistryKey key, string valueName)
        {
            return key.GetValueNames().Any(name => String.Equals(name, valueName, StringComparison.OrdinalIgnoreCase));
        }

        private static void ParseCommand(string commandLine, MenuEntry entry)
        {
            if (String.IsNullOrWhiteSpace(commandLine))
            {
                return;
            }

            string value = commandLine;
            if (value.StartsWith("\"", StringComparison.Ordinal))
            {
                int closingQuote = FindUnescapedQuote(value, 1);
                if (closingQuote > 0)
                {
                    entry.Executable = value.Substring(0, closingQuote + 1);
                    entry.Parameters = value.Substring(closingQuote + 1).Trim();
                    return;
                }
            }

            int executableEnd = FindUnquotedExecutableEnd(value, out string executable);
            entry.Executable = executable;
            entry.Parameters = value.Substring(executableEnd).Trim();
        }

        private static int FindUnescapedQuote(string commandLine, int startIndex)
        {
            for (int index = startIndex; index < commandLine.Length; index++)
            {
                if (commandLine[index] == '"' && HasEvenBackslashPrefix(commandLine, index))
                {
                    return index;
                }
            }

            return -1;
        }

        private static int FindUnquotedExecutableEnd(string commandLine, out string executable)
        {
            string[] executableExtensions = { ".exe", ".com", ".bat", ".cmd" };
            int extensionMatch = -1;
            int firstSpace = -1;
            for (int index = 0; index < commandLine.Length; index++)
            {
                if (!Char.IsWhiteSpace(commandLine[index]))
                {
                    continue;
                }

                if (firstSpace < 0)
                {
                    firstSpace = index;
                }

                string candidate = commandLine.Substring(0, index).TrimEnd();
                string expandedCandidate = Environment.ExpandEnvironmentVariables(candidate);
                if (System.IO.File.Exists(expandedCandidate))
                {
                    executable = candidate;
                    return index;
                }

                if (!System.IO.Path.HasExtension(expandedCandidate)
                    && System.IO.File.Exists(expandedCandidate + ".exe"))
                {
                    executable = candidate + ".exe";
                    return index;
                }

                foreach (string extension in executableExtensions)
                {
                    if (candidate.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    {
                        if (extensionMatch < 0)
                        {
                            extensionMatch = index;
                        }
                    }
                }
            }

            if (extensionMatch >= 0)
            {
                executable = commandLine.Substring(0, extensionMatch).TrimEnd();
                return extensionMatch;
            }

            int end = firstSpace < 0 ? commandLine.Length : firstSpace;
            executable = commandLine.Substring(0, end).TrimEnd();
            return end;
        }

        private static bool HasEvenBackslashPrefix(string value, int quoteIndex)
        {
            int backslashes = 0;
            for (int index = quoteIndex - 1; index >= 0 && value[index] == '\\'; index--)
            {
                backslashes++;
            }

            return backslashes % 2 == 0;
        }
    }
}
