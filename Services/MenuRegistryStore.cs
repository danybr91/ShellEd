using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ShellEd
{
    /// <summary>Lee y guarda las entradas de menú configuradas en el Registro de Windows.</summary>
    internal static class MenuRegistryStore
    {
        private const string ClassesPath = @"Software\Classes\";
        private const string OwnedValue = "ShellEdOwned";
        private static readonly Dictionary<MenuEditorMode, List<MenuEntryRegistryLocation>> loadedLocations =
            new Dictionary<MenuEditorMode, List<MenuEntryRegistryLocation>>();

        public static IList<MenuEntry> Load(MenuEditorMode mode)
        {
            List<MenuEntry> entries = new List<MenuEntry>();
            List<MenuEntryRegistryLocation> locations = new List<MenuEntryRegistryLocation>();
            foreach (string scope in GetScopes(mode))
            {
                using (RegistryKey verbs = Registry.ClassesRoot.OpenSubKey(scope))
                {
                    ReadEntries(verbs, scope, mode == MenuEditorMode.Extended, entries, locations);
                }
            }

            loadedLocations[mode] = locations;
            return entries;
        }

        public static void SaveAll(IDictionary<MenuEditorMode, ObservableCollection<MenuEntry>> entriesByMode)
        {
            List<MenuEntryRegistryLocation> original = loadedLocations.Values.SelectMany(locations => locations)
                .GroupBy(location => location.Identity, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToList();
            HashSet<string> retained = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (MenuEditorMode mode in Enum.GetValues(typeof(MenuEditorMode)))
            {
                string targetScope = GetScopes(mode)[0];
                foreach (MenuEntry entry in entriesByMode[mode])
                {
                    SaveEntry(entry, mode, targetScope, retained);
                }
            }

            foreach (MenuEntryRegistryLocation location in original)
            {
                if (!retained.Contains(location.Identity))
                {
                    bool removedWithParent = original.Any(parent => !ReferenceEquals(parent, location)
                        && !retained.Contains(parent.Identity)
                        && (location.Identity.StartsWith(parent.Identity + @"\ExtendedSubCommandsKey\Shell\", StringComparison.OrdinalIgnoreCase)
                            || location.Identity.StartsWith(parent.Identity + @"\shell\", StringComparison.OrdinalIgnoreCase)));
                    if (!removedWithParent)
                    {
                        RemoveEntry(location);
                    }
                }
            }

            foreach (MenuEditorMode mode in Enum.GetValues(typeof(MenuEditorMode)))
            {
                loadedLocations[mode] = CollectLocations(entriesByMode[mode]);
            }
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
            IList<MenuEntry> entries, IList<MenuEntryRegistryLocation> locations)
        {
            if (verbs == null)
            {
                return;
            }

            foreach (string keyName in verbs.GetSubKeyNames().OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
            {
                using (RegistryKey key = verbs.OpenSubKey(keyName))
                {
                    if (key == null || HasValue(key, "LegacyDisable"))
                    {
                        continue;
                    }

                    bool isExtended = HasValue(key, "Extended");
                    if (extendedOnly.HasValue && isExtended != extendedOnly.Value)
                    {
                        continue;
                    }

                    string childScope = scope + "\\" + keyName + @"\ExtendedSubCommandsKey\Shell";
                    MenuEntry entry = ReadEntry(key, keyName, childScope, locations);
                    MenuEntryRegistryLocation location = CreateLocation(scope, keyName, isExtended, key);
                    entry.IsExtended = isExtended;
                    entry.IsReadOnly = HasValue(key, "SubCommands");
                    entry.RegistryMetadata = new MenuEntryRegistryMetadata();
                    entry.RegistryMetadata.Locations.Add(location);
                    entries.Add(entry);
                    locations.Add(location);
                }
            }
        }

        private static MenuEntry ReadEntry(RegistryKey key, string keyName, string childScope,
            IList<MenuEntryRegistryLocation> locations)
        {
            string rawName = GetRawDisplayName(key);
            MenuEntry entry = new MenuEntry
            {
                Name = ShellDisplayResolver.ResolveName(rawName, keyName),
                Icon = Convert.ToString(key.GetValue("Icon")),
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
                    string actualChildScope = childScope.EndsWith(@"ExtendedSubCommandsKey\Shell", StringComparison.OrdinalIgnoreCase)
                        ? childScope
                        : childScope.Substring(0, childScope.Length - @"ExtendedSubCommandsKey\Shell".Length) + childPath;
                    ReadEntries(children, actualChildScope, null, entry.Children, locations);
                }
                else
                {
                    using (RegistryKey command = key.OpenSubKey("command"))
                    {
                        ParseCommand(Convert.ToString(command?.GetValue("")), entry);
                    }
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
                    OriginalIcon = Convert.ToString(mergedKey.GetValue("Icon")),
                    OriginalChildren = GetChildNames(mergedKey),
                    Snapshot = SnapshotKey(mergedKey)
                };
            }
        }

        private static bool HasSubmenu(RegistryKey key)
        {
            using (RegistryKey children = key.OpenSubKey(@"ExtendedSubCommandsKey\Shell") ?? key.OpenSubKey("shell"))
            {
                return children != null;
            }
        }

        private static string ReadCommandPart(RegistryKey key, bool executable)
        {
            using (RegistryKey command = key.OpenSubKey("command"))
            {
                MenuEntry entry = new MenuEntry();
                ParseCommand(Convert.ToString(command?.GetValue("")), entry);
                return executable ? entry.Executable : entry.Parameters;
            }
        }

        private static List<string> GetChildNames(RegistryKey key)
        {
            using (RegistryKey children = key.OpenSubKey(@"ExtendedSubCommandsKey\Shell") ?? key.OpenSubKey("shell"))
            {
                return children == null ? new List<string>() : children.GetSubKeyNames().ToList();
            }
        }

        private static MenuRegistryKeySnapshot SnapshotKey(RegistryKey key)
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

        private static void SaveEntry(MenuEntry entry, MenuEditorMode mode, string targetScope, ISet<string> retained)
        {
            MenuEntryRegistryLocation location = entry.RegistryMetadata?.Locations.FirstOrDefault();
            bool isNew = location == null;
            string scope = location?.ScopePath ?? entry.NewEntryScope ?? targetScope;
            string keyName = location?.KeyName ?? "ShellEd_" + Guid.NewGuid().ToString("N");
            string relativePath = scope + "\\" + keyName;
            retained.Add(location?.Identity ?? "HKEY_CLASSES_ROOT\\" + relativePath);

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(ClassesPath + relativePath))
            {
                if (location?.Snapshot != null && !location.HasCurrentUser)
                {
                    RestoreSnapshot(key, location.Snapshot);
                }

                key.DeleteValue("LegacyDisable", false);
                key.DeleteValue("Extended", false);
                if (isNew)
                {
                    key.SetValue(OwnedValue, 1, RegistryValueKind.DWord);
                }
                WriteDisplayName(key, entry.Name, location);
                WriteIcon(key, entry.Icon);
                if (entry.IsExtended)
                {
                    key.SetValue("Extended", String.Empty, RegistryValueKind.String);
                }

                if (entry.Kind == MenuEntryKind.Menu)
                {
                    key.DeleteSubKeyTree("command", false);
                    string childPath = GetChildKeyPath(key);
                    using (RegistryKey children = key.CreateSubKey(childPath))
                    {
                        WriteChildren(children, entry.Children, mode, scope + "\\" + keyName + "\\" + childPath, retained);
                    }
                }
                else if (!String.IsNullOrWhiteSpace(entry.Executable))
                {
                    key.DeleteSubKeyTree(@"ExtendedSubCommandsKey\Shell", false);
                    key.DeleteSubKeyTree("shell", false);
                    using (RegistryKey command = key.CreateSubKey("command"))
                    {
                        command.SetValue("", BuildCommand(entry), RegistryValueKind.String);
                    }
                }

                if (location == null)
                {
                    location = new MenuEntryRegistryLocation
                    {
                        RegistryRoot = "HKEY_CLASSES_ROOT",
                        ScopePath = scope,
                        KeyName = keyName,
                        Source = MenuEntryRegistrySource.CurrentUser,
                        HasCurrentUser = true,
                        IsExtended = entry.IsExtended,
                        IsLegacyShellEd = isNew,
                        OriginalKind = entry.Kind
                    };
                    entry.RegistryMetadata = new MenuEntryRegistryMetadata();
                    entry.RegistryMetadata.Locations.Add(location);
                }
                else
                {
                    location.HasCurrentUser = true;
                    location.Source = location.HasLocalMachine ? MenuEntryRegistrySource.Merged : MenuEntryRegistrySource.CurrentUser;
                    location.IsExtended = entry.IsExtended;
                }

                location.Snapshot = SnapshotKey(key);
                location.OriginalName = entry.Name;
                location.ResolvedOriginalName = entry.Name;
            }
        }

        private static string GetChildKeyPath(RegistryKey key)
        {
            using (RegistryKey extended = key.OpenSubKey(@"ExtendedSubCommandsKey\Shell"))
            using (RegistryKey legacy = key.OpenSubKey("shell"))
            {
                return extended != null || legacy == null ? @"ExtendedSubCommandsKey\Shell" : "shell";
            }
        }

        private static void WriteChildren(RegistryKey children, IEnumerable<MenuEntry> entries, MenuEditorMode mode,
            string scope, ISet<string> retained)
        {
            foreach (MenuEntry child in entries)
            {
                SaveEntry(child, mode, scope, retained);
            }
        }

        private static void WriteDisplayName(RegistryKey key, string name, MenuEntryRegistryLocation location)
        {
            if (location != null && String.Equals(name, location.ResolvedOriginalName, StringComparison.Ordinal))
            {
                return;
            }

            bool usedMuiVerb = location?.Snapshot?.Values.ContainsKey("MUIVerb") == true;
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

        private static void RestoreSnapshot(RegistryKey key, MenuRegistryKeySnapshot snapshot)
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

        private static void RemoveEntry(MenuEntryRegistryLocation location)
        {
            string path = ClassesPath + location.ScopePath + "\\" + location.KeyName;
            if (location.HasLocalMachine)
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(path))
                {
                    key.SetValue("LegacyDisable", String.Empty, RegistryValueKind.String);
                }
            }
            else
            {
                Registry.CurrentUser.DeleteSubKeyTree(path, false);
            }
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

        private static string BuildCommand(MenuEntry entry)
        {
            string executable = (entry.Executable ?? String.Empty).Trim();
            if (executable.Length == 0)
            {
                throw new InvalidOperationException("Cada entrada necesita la ruta de un programa.");
            }

            return "\"" + executable.Replace("\"", "\\\"") + "\" " + (entry.Parameters ?? String.Empty).Trim();
        }

        private static void ParseCommand(string commandLine, MenuEntry entry)
        {
            if (String.IsNullOrWhiteSpace(commandLine))
            {
                return;
            }

            string value = commandLine.Trim();
            if (value.StartsWith("\"", StringComparison.Ordinal))
            {
                int closingQuote = value.IndexOf('"', 1);
                if (closingQuote > 0)
                {
                    entry.Executable = value.Substring(1, closingQuote - 1);
                    entry.Parameters = value.Substring(closingQuote + 1).Trim();
                    return;
                }
            }

            int space = value.IndexOf(' ');
            entry.Executable = space < 0 ? value : value.Substring(0, space);
            entry.Parameters = space < 0 ? String.Empty : value.Substring(space + 1).Trim();
        }
    }
}
