using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace ShellEd
{
    /// <summary>Carpeta con el componente, los datos de las entradas propias y los paquetes firmados.</summary>
    internal sealed class ModernMenuStorage
    {
        public ModernMenuStorage(string root = null)
        {
            Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShellEd", "MenuModerno");
        }

        public string Root { get; }
        public string Component => Path.Combine(Root, "componente");
        public string Data => Path.Combine(Root, "data");
        public string Reserves => Path.Combine(Root, "reservas");
        public string Removed => Path.Combine(Root, "quitadas");

        public string GetDataPath(int slot) => Path.Combine(Data, ModernMenuSlots.GetDataFileName(slot));

        /// <summary>Huecos con datos, aunque no se puedan leer: nunca se dan por libres.</summary>
        public IList<int> GetUsedSlots()
        {
            if (!Directory.Exists(Data)) return new List<int>();
            return Directory.GetFiles(Data, "*.json")
                .Select(file => Guid.TryParse(Path.GetFileNameWithoutExtension(file), out Guid id) ? ModernMenuSlots.GetSlot(id) : 0)
                .Where(slot => slot > 0).OrderBy(slot => slot).ToList();
        }

        /// <summary>Lee las entradas en el orden en que aparecen, que es el de sus huecos.</summary>
        public IList<(int Slot, ModernMenuNode Node)> Load(out int unreadable)
        {
            var entries = new List<(int, ModernMenuNode)>();
            unreadable = 0;
            foreach (int slot in GetUsedSlots())
            {
                try
                {
                    entries.Add((slot, ModernMenuNode.Read(GetDataPath(slot))));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
                {
                    unreadable++;
                }
            }
            return entries;
        }

        public string ReadText(int slot) => File.Exists(GetDataPath(slot)) ? File.ReadAllText(GetDataPath(slot)) : null;

        /// <summary>Escribe los datos de un hueco, o los borra si no hay texto.</summary>
        public void WriteText(int slot, string json)
        {
            if (json != null) WriteAtomically(GetDataPath(slot), json);
            else if (Directory.Exists(Data)) File.Delete(GetDataPath(slot));
        }

        /// <summary>Sustituye el archivo de una vez: quien lo lea verá el contenido anterior o el nuevo, nunca uno a medias.</summary>
        public static void WriteAtomically(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new StreamWriter(stream))
                {
                    writer.Write(text);
                    writer.Flush();
                    stream.Flush(true);
                }

                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        File.Move(temporary, path, true);
                        return;
                    }
                    catch (Exception error) when (attempt < 40 && error is IOException or UnauthorizedAccessException)
                    {
                        // Otro programa, como un antivirus, puede tener abierto el archivo un instante, varias veces seguidas.
                        Thread.Sleep(50);
                    }
                }
            }
            finally
            {
                File.Delete(temporary);
            }
        }
    }
}
