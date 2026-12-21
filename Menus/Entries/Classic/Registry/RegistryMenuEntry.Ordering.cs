using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ShellEd
{
    public sealed partial class RegistryMenuEntry
    {
        private static bool SaveStaticVerbOrder(
            IDictionary<MenuEditorMode, ObservableCollection<MenuEntry>> entriesByMode)
        {
            bool changed = false;
            foreach (var mode in entriesByMode.Keys)
            {
                if (!loadedLocations.TryGetValue(mode, out var locations)) continue;
                var current = Descendants(entriesByMode[mode]).Where(entry => entry.CanReorder && entry.RegistryMetadata != null)
                    .SelectMany(entry => entry.RegistryMetadata.Locations).ToList();
                foreach (string scope in locations.Select(location => location.ScopePath).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var original = locations.Where(location => StringComparer.OrdinalIgnoreCase.Equals(location.ScopePath, scope))
                        .Select(location => location.KeyName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var desired = current.Where(location => StringComparer.OrdinalIgnoreCase.Equals(location.ScopePath, scope)
                            && original.Contains(location.KeyName, StringComparer.OrdinalIgnoreCase))
                        .Select(location => location.KeyName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var previous = original.Where(name => desired.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList();
                    if (desired.Count < 2 || previous.SequenceEqual(desired, StringComparer.OrdinalIgnoreCase)) continue;

                    using var source = Registry.ClassesRoot.OpenSubKey(scope);
                    if (source == null) continue;
                    string registered = source.GetValue("") as string;
                    string order = StaticVerbOrdering.MergeOrder(source.GetSubKeyNames(), registered, desired);
                    if (StringComparer.OrdinalIgnoreCase.Equals(order, registered))
                    {
                        changed = true;
                        continue;
                    }

                    using var target = Registry.CurrentUser.CreateSubKey(ClassesPath + scope);
                    target.SetValue("", order, RegistryValueKind.String);
                    changed = true;
                }
            }
            return changed;
        }

        private static IEnumerable<MenuEntry> Descendants(IEnumerable<MenuEntry> entries)
        {
            foreach (var entry in entries)
            {
                yield return entry;
                foreach (var child in Descendants(entry.Children)) yield return child;
            }
        }
    }
}
