using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ShellEd
{
    /// <summary>Busca en todos los menús clásicos lo que se ha creado con ShellEd.</summary>
    public sealed partial class RegistryMenuEntry
    {
        private const string CreatedValue = "ShellEdCreated";
        private const string OwnKeyPrefix = "ShellEd_";

        /// <summary>
        /// Lee las entradas con la marca de ShellEd de todos los sitios y extensiones. De los menús de otros programas,
        /// también lo que se haya añadido dentro. Lo que solo tiene el nombre de clave de ShellEd se devuelve como dudoso.
        /// </summary>
        internal static IList<AddedEntry> FindAdded()
        {
            var found = new List<AddedEntry>();
            string[] types;
            using (RegistryKey associations = Registry.ClassesRoot.OpenSubKey(ExtensionScopePrefix.TrimEnd('\\'))) types = associations?.GetSubKeyNames() ?? Array.Empty<string>();
            foreach (string scope in GetScopes(MenuEditorMode.Extended).Append(DesktopScope).Concat(types.Select(type => ExtensionScopePrefix + type + @"\shell")))
            {
                using RegistryKey verbs = Registry.ClassesRoot.OpenSubKey(scope);
                foreach (string name in verbs?.GetSubKeyNames() ?? Array.Empty<string>())
                {
                    using RegistryKey key = verbs.OpenSubKey(name);
                    if (key == null || HasValue(key, "LegacyDisable") || Add(key, scope, name)) continue;

                    using RegistryKey children = OpenChildren(key);
                    // El nombre completo incluye la raíz, que aquí sobra.
                    string childScope = children?.Name.Substring(children.Name.IndexOf(scope + "\\" + name, StringComparison.OrdinalIgnoreCase));
                    foreach (string childName in children?.GetSubKeyNames() ?? Array.Empty<string>())
                    {
                        using RegistryKey child = children.OpenSubKey(childName);
                        if (child != null && !HasValue(child, "LegacyDisable")) Add(child, childScope, childName);
                    }
                }
            }
            return found;

            bool Add(RegistryKey key, string scope, string name)
            {
                bool isOwned = key.GetValue(OwnedValue) is 1;
                if (!isOwned && !name.StartsWith(OwnKeyPrefix, StringComparison.OrdinalIgnoreCase)) return false;
                string path = scope + "\\" + name;
                using RegistryKey machine = Registry.LocalMachine.OpenSubKey(ClassesPath + path);
                bool isMenu = HasSubmenu(key);
                found.Add(new AddedEntry
                {
                    Identity = path.ToLowerInvariant(),
                    Path = path,
                    Name = ShellDisplayResolver.ResolveName(GetRawDisplayName(key), name),
                    Content = isMenu ? AddedEntry.DescribeMenu(GetChildNames(key).Count) : ReadCommandLine(key),
                    Place = MenuScopeDescription.DescribeWithMenu(path),
                    Extensions = GetExtension(GetRootScope(path + "\\")),
                    Created = ReadCreated(key, name),
                    IsMachine = machine != null,
                    State = isOwned ? AddedEntryState.Present : AddedEntryState.Doubtful
                });
                return true;
            }
        }

        /// <summary>Quita una entrada de cualquier menú y conserva una copia en «Entradas quitadas».</summary>
        internal static void Remove(AddedEntry entry)
        {
            int separator = entry.Path.LastIndexOf('\\');
            string scope = entry.Path.Substring(0, separator), name = entry.Path.Substring(separator + 1);
            bool isDoubtful;
            using (RegistryKey key = Registry.ClassesRoot.OpenSubKey(entry.Path))
            {
                if (key == null) throw new InvalidOperationException("Ha cambiado o ya no está.");
                isDoubtful = key.GetValue(OwnedValue) is not 1;
            }
            if (isDoubtful != (entry.State == AddedEntryState.Doubtful)) throw new InvalidOperationException("Ha cambiado o ya no está.");
            RemovedEntryStore.Remove(new MenuEntryRegistryLocation { ScopePath = scope, KeyName = name, ResolvedOriginalName = entry.Name }, entry.IsMachine);
            UpdateEmptyMark(scope, entry.IsMachine);
        }

        /// <summary>Fecha guardada o, en lo creado con versiones anteriores, la que lleva el nombre de la clave.</summary>
        private static DateTime? ReadCreated(RegistryKey key, string name)
        {
            if (AddedEntry.ParseDate(key.GetValue(CreatedValue) as string) is { } created) return created;
            return key.GetValue(OwnedValue) is 1 && name.StartsWith(OwnKeyPrefix, StringComparison.OrdinalIgnoreCase) && name.Length >= OwnKeyPrefix.Length + 16
                && long.TryParse(name.AsSpan(OwnKeyPrefix.Length, 16), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long ticks)
                && ticks > new DateTime(2020, 1, 1).Ticks && ticks <= DateTime.UtcNow.Ticks ? new DateTime(ticks, DateTimeKind.Utc) : null;
        }
    }
}
