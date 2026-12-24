using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ShellEd
{
    /// <summary>Cambia una entrada entre todos los archivos y los de una extensión.</summary>
    public sealed partial class RegistryMenuEntry
    {
        internal const string AllFilesScope = @"*\shell";

        /// <summary>Ámbito al que pasará al guardarla, o null si sigue en el suyo.</summary>
        internal string PendingScope { get; private set; }

        /// <summary>Ámbito de una entrada, contando el cambio que tenga sin guardar.</summary>
        internal static string GetScope(MenuEntry entry) => (entry as RegistryMenuEntry)?.PendingScope ?? GetSavedScope(entry);

        internal static string GetSavedScope(MenuEntry entry) => entry.RegistryMetadata?.Locations.FirstOrDefault()?.ScopePath ?? entry.NewEntryScope;

        internal static string GetExtensionScope(string extension) => extension == null ? AllFilesScope : ExtensionScopePrefix + extension + @"\shell";

        /// <summary>Extensión a la que se limita un ámbito, o null.</summary>
        internal static string GetExtension(string scope) =>
            scope?.StartsWith(ExtensionScopePrefix, StringComparison.OrdinalIgnoreCase) == true ? scope.Split('\\')[1] : null;

        /// <summary>Prepara el cambio de ámbito. No llega al Registro hasta guardar la entrada.</summary>
        internal void SetScope(string scope)
        {
            if (RegistryMetadata == null) NewEntryScope = scope;
            else PendingScope = scope.Equals(RegistryMetadata.Locations[0].ScopePath, StringComparison.OrdinalIgnoreCase) ? null : scope;
        }

        /// <summary>
        /// Pasa la clave a su ámbito nuevo con todo lo que tenga, también lo que ShellEd no muestra. Solo borra la anterior
        /// después de comprobar la copia; si algo falla, todo queda como estaba.
        /// </summary>
        private void MoveToPendingScope()
        {
            MenuEntryRegistryLocation location = RegistryMetadata.Locations[0];
            string keyName = location.KeyName;
            string oldPath = location.ScopePath + "\\" + keyName;
            using (RegistryKey existing = Registry.ClassesRoot.OpenSubKey(PendingScope + "\\" + keyName))
            {
                if (existing != null) keyName = CreateKeyName();
            }
            string newPath = PendingScope + "\\" + keyName;

            var copies = new List<(RegistryKey Root, MenuRegistryKeySnapshot Content)>();
            foreach (RegistryKey root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                using RegistryKey source = root.OpenSubKey(ClassesPath + oldPath);
                if (source != null) copies.Add((root, SnapshotKey(source)));
            }
            if (copies.Count == 0) throw new InvalidOperationException("La entrada ya no existe. Pulsa «Refrescar» para volver a leer el menú.");

            try
            {
                foreach (var (root, content) in copies)
                {
                    using RegistryKey target = root.CreateSubKey(ClassesPath + newPath);
                    RestoreSnapshot(target, content);
                    if (!HasSameContent(content, SnapshotKey(target))) throw new IOException("No se pudo copiar entera a su sitio nuevo.");
                    UpdateSubmenuReferences(target, oldPath, newPath);
                }
                foreach (var (root, _) in copies) root.DeleteSubKeyTree(ClassesPath + oldPath);
            }
            catch
            {
                foreach (var (root, content) in copies)
                {
                    try
                    {
                        using (RegistryKey source = root.OpenSubKey(ClassesPath + oldPath))
                        {
                            if (source == null || !HasSameContent(content, SnapshotKey(source)))
                            {
                                using RegistryKey target = root.CreateSubKey(ClassesPath + oldPath);
                                RestoreSnapshot(target, content);
                            }
                        }
                        root.DeleteSubKeyTree(ClassesPath + newPath, false);
                    }
                    catch (Exception error) when (error is UnauthorizedAccessException or IOException or System.Security.SecurityException)
                    {
                        // Sin permiso para escribir ahí tampoco se había cambiado nada.
                    }
                }
                throw;
            }

            location.ScopePath = PendingScope;
            location.KeyName = keyName;
            PendingScope = null;
            using (RegistryKey current = Registry.ClassesRoot.OpenSubKey(newPath)) location.Snapshot = SnapshotKey(current);
            foreach (MenuEntry child in Children) FollowMenu(child, this);
            RemovedEntryStore.MoveMenu(oldPath, newPath);
        }

        /// <summary>Actualiza dónde está un elemento cuyo menú puede haber cambiado de sitio.</summary>
        internal static void FollowMenu(MenuEntry child, MenuEntry menu)
        {
            MenuEntryRegistryLocation location = child.RegistryMetadata?.Locations[0], parent = menu.RegistryMetadata.Locations[0];
            if (location == null) return;
            string folder = location.ScopePath.EndsWith(@"\" + SubmenuReferenceValue + @"\Shell", StringComparison.OrdinalIgnoreCase) ? SubmenuReferenceValue + @"\Shell" : "shell";
            string previous = location.Identity;
            location.ScopePath = parent.ScopePath + "\\" + parent.KeyName + "\\" + folder;
            if (removedCopies.Remove(previous, out string copy)) removedCopies[location.Identity] = copy;
        }

        private static bool HasSameContent(MenuRegistryKeySnapshot first, MenuRegistryKeySnapshot second)
        {
            return first.Values.Count == second.Values.Count && first.SubKeys.Count == second.SubKeys.Count
                && first.Values.All(item => second.Values.TryGetValue(item.Key, out var value) && value.Kind == item.Value.Kind && HasSameValue(item.Value.Value, value.Value))
                && first.SubKeys.All(item => second.SubKeys.TryGetValue(item.Key, out var key) && HasSameContent(item.Value, key));
        }

        private static bool HasSameValue(object first, object second) => first is Array items && second is Array others
            ? items.Cast<object>().SequenceEqual(others.Cast<object>()) : Equals(first, second);
    }
}
