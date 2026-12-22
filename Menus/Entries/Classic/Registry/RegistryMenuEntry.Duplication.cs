using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShellEd
{
    public sealed partial class RegistryMenuEntry
    {
        /// <summary>Entrada del Registro de la que procede una copia aún sin guardar.</summary>
        internal MenuEntryRegistryLocation CopiedFrom { get; private set; }

        /// <summary>Crea una copia sin guardar de la entrada y de todo su contenido.</summary>
        internal RegistryMenuEntry Duplicate()
        {
            MenuEntryRegistryLocation location = RegistryMetadata?.Locations.FirstOrDefault();
            RegistryMenuEntry copy = new RegistryMenuEntry
            {
                Name = Name,
                Kind = Kind,
                Executable = Executable,
                Parameters = Parameters,
                Icon = Icon,
                IsIconExplicitlyCleared = IsIconExplicitlyCleared,
                DisplayIcon = DisplayIcon,
                IsExtended = IsExtended,
                HasSubCommands = HasSubCommands,
                CopiedFrom = location == null ? CopiedFrom : ReadCopySource(location)
            };
            foreach (RegistryMenuEntry child in Children.OfType<RegistryMenuEntry>())
            {
                copy.Children.Add(child.Duplicate());
            }
            return copy;
        }

        private MenuEntryRegistryLocation ReadCopySource(MenuEntryRegistryLocation location)
        {
            using RegistryKey key = Registry.ClassesRoot.OpenSubKey(location.ScopePath + "\\" + location.KeyName);
            MenuEntryRegistryLocation source = key == null
                ? location.Clone()
                : CreateLocation(location.ScopePath, location.KeyName, location.IsExtended, key);
            // Los elementos editables se copian aparte; aquí solo quedan los que ShellEd no puede mostrar, sin los submenús.
            MenuRegistryKeySnapshot children = GetChildrenSnapshot(source.Snapshot);
            source.OriginalChildren = (location.OriginalChildren ?? new List<string>())
                .Except(Children.SelectMany(child => child.RegistryMetadata?.Locations ?? new List<MenuEntryRegistryLocation>())
                    .Select(child => child.KeyName), StringComparer.OrdinalIgnoreCase)
                .Where(name => children?.SubKeys.TryGetValue(name, out MenuRegistryKeySnapshot child) == true && !IsSubmenu(child))
                .ToList();
            if (String.IsNullOrWhiteSpace(source.OriginalName))
            {
                // El nombre visible salía del nombre de la clave, que en la copia es otro.
                source.ResolvedOriginalName = null;
            }
            return source;
        }

        /// <summary>Escribe los valores de la entrada original, incluidos los que ShellEd no edita.</summary>
        private static void RestoreCopySource(RegistryKey key, MenuEntryRegistryLocation source, string newPath)
        {
            MenuRegistryKeySnapshot snapshot = source.Snapshot.Clone();
            MenuRegistryKeySnapshot children = GetChildrenSnapshot(snapshot);
            if (children != null)
            {
                children.Values.Remove("");
                foreach (string name in children.SubKeys.Keys
                    .Where(name => !source.OriginalChildren.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList())
                {
                    children.SubKeys.Remove(name);
                }
            }

            RestoreSnapshot(key, snapshot);
            UpdateSubmenuReferences(key, source.ScopePath + "\\" + source.KeyName, newPath);
        }

        private static MenuRegistryKeySnapshot GetChildrenSnapshot(MenuRegistryKeySnapshot menu)
        {
            if (menu.SubKeys.TryGetValue(SubmenuReferenceValue, out MenuRegistryKeySnapshot extended)
                && extended.SubKeys.TryGetValue("Shell", out MenuRegistryKeySnapshot children))
            {
                return children;
            }
            return menu.SubKeys.TryGetValue("shell", out children) ? children : null;
        }

        private static bool IsSubmenu(MenuRegistryKeySnapshot entry)
        {
            return GetChildrenSnapshot(entry) != null || entry.Values.ContainsKey("SubCommands")
                || entry.Values.ContainsKey(SubmenuReferenceValue);
        }
    }
}
