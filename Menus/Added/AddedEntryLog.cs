using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace ShellEd
{
    /// <summary>
    /// Anota lo creado con ShellEd, para saber qué se ha borrado después sin él. Lo que existe se lee siempre de Windows: el
    /// registro solo añade lo que falta.
    /// </summary>
    internal sealed class AddedEntryLog
    {
        private const string SettingsPath = @"Software\ShellEd";
        private const string LogValue = "Added";
        private readonly ModernMenuService modernMenu;

        /// <param name="modernMenu">Menú moderno, o null si esta versión de Windows no lo tiene.</param>
        public AddedEntryLog(ModernMenuService modernMenu) => this.modernMenu = modernMenu;

        /// <summary>Lo que hay ahora en Windows.</summary>
        public IList<AddedEntry> Scan() => RegistryMenuEntry.FindAdded().Concat(modernMenu?.FindAdded() ?? Enumerable.Empty<AddedEntry>()).ToList();

        /// <summary>Lo que hay en Windows y lo que se ha borrado sin ShellEd.</summary>
        public IList<AddedEntry> Load()
        {
            IList<AddedEntry> current = Scan();
            HashSet<string> known = current.Select(entry => entry.Identity).Concat(GetRemovedIdentities()).ToHashSet();
            List<AddedEntry> missing = Read().Where(entry => !known.Contains(entry.Identity)).ToList();
            Write(current.Concat(missing));
            return current.Concat(missing).ToList();
        }

        /// <summary>Actualiza el registro después de un cambio hecho con ShellEd.</summary>
        /// <param name="before">Lo que había antes del cambio: si ya no está, se ha quitado, movido o cambiado aquí.</param>
        public void Update(IEnumerable<AddedEntry> before)
        {
            IList<AddedEntry> current = Scan();
            HashSet<string> known = current.Concat(before).Select(entry => entry.Identity).ToHashSet();
            Write(current.Concat(Read().Where(entry => !known.Contains(entry.Identity))));
        }

        public void Remove(AddedEntry entry)
        {
            if (entry.State == AddedEntryState.Missing) Write(Read().Where(item => item.Identity != entry.Identity));
            else if (entry.IsModern) modernMenu.Remove(entry);
            else RegistryMenuEntry.Remove(entry);
        }

        /// <summary>Olvida lo que se quitó y cuya copia se va a eliminar: no se ha borrado sin ShellEd.</summary>
        public void Forget(IEnumerable<RemovedMenuEntry> removed)
        {
            HashSet<string> identities = GetIdentities(removed).ToHashSet();
            Write(Read().Where(entry => !identities.Contains(entry.Identity)));
        }

        /// <summary>Lo que quitó una versión anterior de ShellEd, que no actualizaba el registro, tampoco se ha borrado sin él.</summary>
        private IEnumerable<string> GetRemovedIdentities() => GetIdentities(RemovedEntryStore.Load().Concat(modernMenu?.LoadRemoved() ?? Array.Empty<RemovedMenuEntry>()));

        private IEnumerable<string> GetIdentities(IEnumerable<RemovedMenuEntry> removed) => removed.Where(entry => !entry.IsDamaged)
            .Select(entry => entry.IsModern ? AddedEntry.GetIdentity(modernMenu.ReadRemoved(entry.Id)) : entry.Path.ToLowerInvariant());

        private static List<AddedEntry> Read()
        {
            using RegistryKey settings = Registry.CurrentUser.OpenSubKey(SettingsPath);
            try
            {
                return JsonSerializer.Deserialize<List<StoredEntry>>(settings?.GetValue(LogValue) as string ?? "[]").Select(entry => entry.ToEntry()).ToList();
            }
            catch (JsonException)
            {
                return new List<AddedEntry>();
            }
        }

        private static void Write(IEnumerable<AddedEntry> entries)
        {
            using RegistryKey settings = Registry.CurrentUser.CreateSubKey(SettingsPath);
            settings.SetValue(LogValue, JsonSerializer.Serialize(entries.Where(entry => entry.State is not (AddedEntryState.Doubtful or AddedEntryState.Damaged))
                .Select(entry => new StoredEntry(entry.Identity, entry.Name, entry.Content, entry.Place, entry.Extensions, entry.Created, entry.IsModern))), RegistryValueKind.String);
        }

        private sealed record StoredEntry(string Identity, string Name, string Content, string Place, string Extensions, DateTime? Created, bool IsModern)
        {
            public AddedEntry ToEntry() => new()
            {
                Identity = Identity, Name = Name, Content = Content, Place = Place, Extensions = Extensions, Created = Created, IsModern = IsModern,
                State = AddedEntryState.Missing
            };
        }
    }
}
