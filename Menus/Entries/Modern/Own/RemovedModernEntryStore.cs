using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ShellEd
{
    /// <summary>Conserva una copia de las entradas quitadas del menú moderno para poder recuperarlas.</summary>
    internal static class RemovedModernEntryStore
    {
        public static string Add(ModernMenuStorage storage, ModernMenuNode node)
        {
            string id = Guid.NewGuid().ToString("N");
            ModernMenuStorage.WriteAtomically(GetPath(storage, id), node.ToJson());
            return id;
        }

        public static IList<RemovedMenuEntry> Load(ModernMenuStorage storage)
        {
            var entries = new List<RemovedMenuEntry>();
            if (!Directory.Exists(storage.Removed)) return entries;
            foreach (string file in Directory.GetFiles(storage.Removed, "*.json"))
            {
                try
                {
                    ModernMenuNode node = ModernMenuNode.Read(file);
                    entries.Add(new RemovedMenuEntry
                    {
                        Id = Path.GetFileNameWithoutExtension(file),
                        Name = node.Title,
                        ModernScope = ModernMenuScope.Describe(node) + (node.Menu == null ? null : $" · Dentro de «{node.Menu}»"),
                        RemovedAt = File.GetLastWriteTime(file)
                    });
                }
                catch (JsonException)
                {
                    // No se puede recuperar, pero sí eliminar.
                    entries.Add(new RemovedMenuEntry
                    {
                        Id = Path.GetFileNameWithoutExtension(file), Name = "Sin nombre", ModernScope = "Copia dañada", RemovedAt = File.GetLastWriteTime(file), IsDamaged = true
                    });
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // Otro programa la tiene abierta.
                }
            }
            return entries.OrderByDescending(entry => entry.RemovedAt).ToList();
        }

        public static ModernMenuNode Read(ModernMenuStorage storage, string id) => ModernMenuNode.Read(GetPath(storage, id));

        public static void Delete(ModernMenuStorage storage, string id) => File.Delete(GetPath(storage, id));

        private static string GetPath(ModernMenuStorage storage, string id) => Path.Combine(storage.Removed, id + ".json");
    }
}
