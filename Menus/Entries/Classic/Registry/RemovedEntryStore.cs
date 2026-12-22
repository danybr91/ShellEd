using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ShellEd
{
    /// <summary>Quita entradas del Registro y conserva una copia para recuperarlas.</summary>
    internal static class RemovedEntryStore
    {
        private const string StorePath = @"Software\ShellEd\Removed";
        private const string ClassesPath = @"Software\Classes\";
        private const string DisabledValue = "LegacyDisable";

        public static void Remove(MenuEntryRegistryLocation location, bool removeGlobally)
        {
            string path = location.ScopePath + "\\" + location.KeyName;
            string name = location.ResolvedOriginalName ?? location.KeyName;
            if (removeGlobally)
            {
                Delete(Registry.LocalMachine, path, name, true);
                Delete(Registry.CurrentUser, path, name, false);
                return;
            }

            bool existsForMachine;
            using (RegistryKey machine = Registry.LocalMachine.OpenSubKey(ClassesPath + path))
            {
                existsForMachine = machine != null;
            }

            if (existsForMachine)
            {
                Disable(path, name);
            }
            else
            {
                Delete(Registry.CurrentUser, path, name, false);
            }
        }

        public static IList<RemovedMenuEntry> Load()
        {
            List<RemovedMenuEntry> entries = new List<RemovedMenuEntry>();
            using RegistryKey store = Registry.CurrentUser.OpenSubKey(StorePath);
            foreach (string id in store?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using RegistryKey record = store.OpenSubKey(id);
                if (record?.GetValue("Path") is not string path)
                {
                    continue;
                }

                DateTime.TryParse(record.GetValue("RemovedAt") as string, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out DateTime removedAt);
                entries.Add(new RemovedMenuEntry
                {
                    Id = id,
                    Path = path,
                    Name = record.GetValue("Name") as string ?? path,
                    IsMachine = record.GetValue("Machine") is 1,
                    IsDisabled = record.GetValue("Disabled") is 1,
                    KeyCreated = record.GetValue("KeyCreated") is 1,
                    RemovedAt = removedAt
                });
            }

            return entries.OrderByDescending(entry => entry.RemovedAt).ToList();
        }

        public static void Restore(RemovedMenuEntry entry)
        {
            if (entry.IsDisabled)
            {
                Enable(entry);
            }
            else
            {
                using RegistryKey data = Registry.CurrentUser.OpenSubKey(StorePath + "\\" + entry.Id + @"\Data")
                    ?? throw new InvalidOperationException("No se encuentra la copia de esta entrada.");
                RegistryKey root = entry.IsMachine ? Registry.LocalMachine : Registry.CurrentUser;
                using RegistryKey target = root.CreateSubKey(ClassesPath + entry.Path);
                RestoreMissing(target, RegistryMenuEntry.SnapshotKey(data));
            }

            Registry.CurrentUser.DeleteSubKeyTree(StorePath + "\\" + entry.Id, false);
        }

        private static void Delete(RegistryKey root, string path, string name, bool isMachine)
        {
            using (RegistryKey key = root.OpenSubKey(ClassesPath + path))
            {
                if (key == null)
                {
                    return;
                }

                // La copia se escribe antes de borrar: si algo falla, la entrada sigue siendo recuperable.
                using RegistryKey record = CreateRecord(path, name);
                record.SetValue("Machine", isMachine ? 1 : 0, RegistryValueKind.DWord);
                using RegistryKey data = record.CreateSubKey("Data");
                RegistryMenuEntry.RestoreSnapshot(data, RegistryMenuEntry.SnapshotKey(key));
            }

            root.DeleteSubKeyTree(ClassesPath + path, false);
        }

        private static void Disable(string path, string name)
        {
            bool keyCreated;
            using (RegistryKey existing = Registry.CurrentUser.OpenSubKey(ClassesPath + path))
            {
                if (existing?.GetValue(DisabledValue) != null)
                {
                    return;
                }

                keyCreated = existing == null;
            }

            using (RegistryKey record = CreateRecord(path, name))
            {
                record.SetValue("Disabled", 1, RegistryValueKind.DWord);
                record.SetValue("KeyCreated", keyCreated ? 1 : 0, RegistryValueKind.DWord);
            }

            using RegistryKey key = Registry.CurrentUser.CreateSubKey(ClassesPath + path);
            key.SetValue(DisabledValue, String.Empty, RegistryValueKind.String);
        }

        private static void Enable(RemovedMenuEntry entry)
        {
            bool isEmpty;
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(ClassesPath + entry.Path, true))
            {
                if (key == null)
                {
                    return;
                }

                key.DeleteValue(DisabledValue, false);
                isEmpty = key.ValueCount == 0 && key.SubKeyCount == 0;
            }

            if (entry.KeyCreated && isEmpty)
            {
                Registry.CurrentUser.DeleteSubKey(ClassesPath + entry.Path, false);
            }
        }

        private static RegistryKey CreateRecord(string path, string name)
        {
            RegistryKey record = Registry.CurrentUser.CreateSubKey(StorePath + "\\" + Guid.NewGuid().ToString("N"));
            record.SetValue("Path", path, RegistryValueKind.String);
            record.SetValue("Name", name, RegistryValueKind.String);
            record.SetValue("RemovedAt", DateTime.Now.ToString("o", CultureInfo.InvariantCulture), RegistryValueKind.String);
            return record;
        }

        /// <summary>Completa la clave sin pisar valores que se hayan creado después de quitarla.</summary>
        private static void RestoreMissing(RegistryKey target, MenuRegistryKeySnapshot snapshot)
        {
            string[] existing = target.GetValueNames();
            foreach (KeyValuePair<string, MenuRegistryValueSnapshot> value in snapshot.Values)
            {
                if (!existing.Contains(value.Key, StringComparer.OrdinalIgnoreCase))
                {
                    target.SetValue(value.Key, value.Value.Value, value.Value.Kind);
                }
            }

            foreach (KeyValuePair<string, MenuRegistryKeySnapshot> child in snapshot.SubKeys)
            {
                using RegistryKey childKey = target.CreateSubKey(child.Key);
                RestoreMissing(childKey, child.Value);
            }
        }
    }
}
