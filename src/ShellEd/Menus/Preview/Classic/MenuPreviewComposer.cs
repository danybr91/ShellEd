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
            IList<MenuEntry> editableOrder = editableEntries;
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
                    var matches = string.IsNullOrWhiteSpace(shellEntry.Verb)
                        ? new List<MenuEntry>()
                        : editableEntries.Where(entry => !entry.IsSeparator && !matchedEditableEntries.Contains(entry)
                            && entry.RegistryMetadata?.Locations.Any(location =>
                                string.Equals(location.KeyName, shellEntry.Verb, StringComparison.OrdinalIgnoreCase)) == true).ToList();
                    MenuEntry match = matches.Count == 1 ? matches[0] : null;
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
                || RegistryMenuEntry.HasPreviewChanges(entry)).ToList();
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
                    result.Add(new WindowsMenuEntry { IsSeparator = true });
                }
                result.AddRange(group);
            }

            PlaceUnsavedCopies(result, editableOrder);
            return result;
        }

        /// <summary>Coloca las copias sin guardar, que Windows aún no conoce, detrás de la entrada que las precede.</summary>
        private static void PlaceUnsavedCopies(List<MenuEntry> result, IList<MenuEntry> editableOrder)
        {
            for (int index = 1; index < editableOrder.Count; index++)
            {
                MenuEntry entry = editableOrder[index];
                if (entry.RegistryMetadata != null || (entry as RegistryMenuEntry)?.CopiedFrom == null || !result.Contains(entry)) continue;

                MenuEntry previous = editableOrder.Take(index).LastOrDefault(result.Contains);
                if (previous == null) continue;
                result.Remove(entry);
                result.Insert(result.IndexOf(previous) + 1, entry);
            }
        }

    }
}
