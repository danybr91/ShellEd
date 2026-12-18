using System;
using System.Collections.Generic;
using System.Linq;

namespace ShellEd
{
    /// <summary>Combina las entradas del Shell con las entradas editables para la vista previa.</summary>
    internal static class MenuPreviewComposer
    {
        public static IList<MenuEntry> Compose(IList<MenuEntry> shellEntries, IList<MenuEntry> editableEntries)
        {
            List<List<MenuEntry>> shellGroups = new List<List<MenuEntry>>();
            List<MenuEntry> shellGroup = new List<MenuEntry>();

            foreach (MenuEntry shellEntry in shellEntries)
            {
                if (shellEntry.IsSeparator)
                {
                    if (shellGroup.Count > 0)
                    {
                        shellGroups.Add(shellGroup);
                        shellGroup = new List<MenuEntry>();
                    }
                    continue;
                }

                shellGroup.Add(shellEntry);
            }

            if (shellGroup.Count > 0)
            {
                shellGroups.Add(shellGroup);
            }

            Dictionary<MenuEntry, MenuEntry> matchedEntries = new Dictionary<MenuEntry, MenuEntry>();
            HashSet<MenuEntry> matchedEditableEntries = new HashSet<MenuEntry>();
            for (int groupIndex = 0; groupIndex < shellGroups.Count; groupIndex++)
            {
                foreach (MenuEntry shellEntry in shellGroups[groupIndex])
                {
                    string shellName = NormalizeMenuName(shellEntry.Name);
                    MenuEntry match = editableEntries.FirstOrDefault(entry =>
                        !entry.IsSeparator && !matchedEditableEntries.Contains(entry)
                        && ResolvedNamesMatch(shellName, entry.RegistryMetadata))
                        ?? editableEntries.FirstOrDefault(entry =>
                            !entry.IsSeparator && !matchedEditableEntries.Contains(entry)
                            && NamesMatch(shellName, entry.Name, entry.RegistryMetadata));
                    if (match != null)
                    {
                        if (!match.IsIconExplicitlyCleared)
                        {
                            match.DisplayIcon = shellEntry.DisplayIcon ?? match.DisplayIcon;
                        }
                        match.IsEnabled = shellEntry.IsEnabled;
                        match.ShortcutText = shellEntry.ShortcutText;
                        matchedEntries.Add(shellEntry, match);
                        matchedEditableEntries.Add(match);
                    }
                }
            }

            // El menú consultado fuera del Explorador omite los verbos exclusivos de sus ventanas.
            foreach (var entry in editableEntries.Where(item => !matchedEditableEntries.Contains(item)))
            {
                var location = entry.RegistryMetadata?.Locations.FirstOrDefault();
                var values = location?.Snapshot?.Values;
                if (location == null || location.ScopePath != @"Folder\shell" || values == null
                    || !values.ContainsKey("OnlyInBrowserWindow")
                    || values.ContainsKey("ProgrammaticAccessOnly") || values.ContainsKey("AppliesTo"))
                {
                    continue;
                }

                var next = matchedEntries.FirstOrDefault(pair =>
                {
                    var other = pair.Value.RegistryMetadata?.Locations.FirstOrDefault();
                    return other != null && other.ScopePath == location.ScopePath
                        && StringComparer.OrdinalIgnoreCase.Compare(other.KeyName, location.KeyName) > 0;
                });
                if (next.Key != null)
                {
                    var group = shellGroups.First(items => items.Contains(next.Key));
                    group.Insert(group.IndexOf(next.Key), entry);
                    matchedEditableEntries.Add(entry);
                }
            }

            editableEntries = editableEntries.Where(entry => matchedEditableEntries.Contains(entry)
                || MenuRegistryStore.HasPreviewChanges(entry)).ToList();
            int insertionGroup = shellGroups.FindIndex(group => group.Any(shellEntry =>
                !shellEntry.IsSeparator && matchedEntries.ContainsKey(shellEntry)));
            if (insertionGroup < 0 && editableEntries.Any(entry => !entry.IsSeparator))
            {
                shellGroups.Add(new List<MenuEntry>());
                insertionGroup = shellGroups.Count - 1;
            }

            List<List<MenuEntry>> mergedGroups = new List<List<MenuEntry>>();
            for (int groupIndex = 0; groupIndex < shellGroups.Count; groupIndex++)
            {
                List<MenuEntry> group = shellGroups[groupIndex];
                List<MenuEntry> mergedGroup = new List<MenuEntry>();

                foreach (MenuEntry shellEntry in group)
                {
                    if (matchedEntries.ContainsKey(shellEntry))
                    {
                        mergedGroup.Add(matchedEntries[shellEntry]);
                        continue;
                    }

                    mergedGroup.Add(shellEntry);
                }

                if (groupIndex == insertionGroup)
                {
                    mergedGroup.AddRange(editableEntries.Where(entry =>
                        !entry.IsSeparator && !matchedEditableEntries.Contains(entry)));
                }

                if (mergedGroup.Count > 0)
                {
                    mergedGroups.Add(mergedGroup);
                }
            }

            List<MenuEntry> result = new List<MenuEntry>();
            foreach (List<MenuEntry> group in mergedGroups)
            {
                if (result.Count > 0)
                {
                    result.Add(new MenuEntry { IsSeparator = true, IsReadOnly = true });
                }
                result.AddRange(group);
            }

            return result;
        }

        private static bool ResolvedNamesMatch(string shellName, MenuEntryRegistryMetadata metadata)
        {
            return metadata?.Locations.Any(location =>
                String.Equals(shellName, NormalizeMenuName(location.ResolvedOriginalName), StringComparison.OrdinalIgnoreCase)) == true;
        }

        private static bool NamesMatch(string shellName, string entryName, MenuEntryRegistryMetadata metadata)
        {
            string normalizedShellName = NormalizeMenuName(shellName);
            if (normalizedShellName.Equals(NormalizeMenuName(entryName), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return metadata?.Locations.Any(location =>
                normalizedShellName.Equals(NormalizeMenuName(location.ResolvedOriginalName), StringComparison.OrdinalIgnoreCase)) == true;
        }

        private static string NormalizeMenuName(string name)
        {
            return (name ?? String.Empty).Replace("&", String.Empty).Trim();
        }
    }
}
