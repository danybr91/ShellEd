using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ShellEd
{
    public sealed partial class RegistryMenuEntry
    {
        private const string NeverDefaultValue = "NeverDefault";

        /// <summary>Ámbitos en los que el orden de las entradas guardadas no es el que tienen en Windows.</summary>
        internal static ISet<string> GetReorderedScopes(IDictionary<MenuEditorMode, ObservableCollection<MenuEntry>> entriesByMode)
        {
            var reordered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var mode in entriesByMode.Keys)
            {
                if (!loadedLocations.TryGetValue(mode, out var locations)) continue;
                var positions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var location in locations) positions.TryAdd(location.Identity, positions.Count);
                var last = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var location in Descendants(entriesByMode[mode]).Where(entry => entry.CanReorder && entry.RegistryMetadata != null)
                    .SelectMany(entry => entry.RegistryMetadata.Locations))
                {
                    if (!positions.TryGetValue(location.Identity, out int position)) continue;
                    if (last.TryGetValue(location.ScopePath, out int previous) && position < previous) reordered.Add(location.ScopePath);
                    last[location.ScopePath] = position;
                }
            }
            return reordered;
        }

        private static bool SaveStaticVerbOrder(
            IDictionary<MenuEditorMode, ObservableCollection<MenuEntry>> entriesByMode, Func<string, bool> includes)
        {
            bool changed = false;
            foreach (var mode in entriesByMode.Keys)
            {
                if (!loadedLocations.TryGetValue(mode, out var locations)) continue;
                var current = Descendants(entriesByMode[mode]).Where(entry => entry.CanReorder && entry.RegistryMetadata != null)
                    .SelectMany(entry => entry.RegistryMetadata.Locations).ToList();
                foreach (string scope in locations.Concat(current).Select(location => location.ScopePath).Distinct(StringComparer.OrdinalIgnoreCase).Where(includes))
                {
                    var original = locations.Where(location => StringComparer.OrdinalIgnoreCase.Equals(location.ScopePath, scope))
                        .Select(location => location.KeyName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var desired = current.Where(location => StringComparer.OrdinalIgnoreCase.Equals(location.ScopePath, scope))
                        .Select(location => location.KeyName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var previous = original.Where(name => desired.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList();
                    var known = desired.Where(name => original.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList();
                    bool hasNewEntries = known.Count != desired.Count;
                    if (desired.Count < 2 || (!hasNewEntries
                        && previous.SequenceEqual(known, StringComparer.OrdinalIgnoreCase))) continue;

                    using var source = Registry.ClassesRoot.OpenSubKey(scope);
                    if (source == null) continue;
                    string registered = source.GetValue("") as string;
                    // Solo se registran las entradas que gestiona ShellEd: nombrar otras puede hacer visibles las que Windows oculta.
                    var managed = Descendants(entriesByMode[mode]).Where(entry => entry.RegistryMetadata != null)
                        .SelectMany(entry => entry.RegistryMetadata.Locations)
                        .Where(location => StringComparer.OrdinalIgnoreCase.Equals(location.ScopePath, scope))
                        .Select(location => location.KeyName).Concat(SplitOrder(registered));
                    string[] allNames = source.GetSubKeyNames();
                    bool hasDefaultVerb = HasDefaultVerb(source, allNames, registered);
                    string[] names = allNames.Where(name => managed.Contains(name, StringComparer.OrdinalIgnoreCase)
                        || (hasDefaultVerb && name.Equals("open", StringComparison.OrdinalIgnoreCase))).ToArray();
                    var registryOrder = StaticVerbOrdering.OrderNames(names, registered)
                        .Where(name => desired.Contains(name, StringComparer.OrdinalIgnoreCase));
                    if (hasNewEntries && registryOrder.SequenceEqual(desired, StringComparer.OrdinalIgnoreCase)) continue;

                    string order = StaticVerbOrdering.MergeOrder(names, registered, desired,
                        HasDefaultAction(scope) && hasDefaultVerb);
                    if (HasDefaultAction(scope) && !hasDefaultVerb) PreventDefaultAction(source, scope, names);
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

        /// <summary>Crea un nombre de clave que queda detrás de los creados antes.</summary>
        private static string CreateKeyName()
        {
            return "ShellEd_" + DateTime.UtcNow.Ticks.ToString("x16") + Guid.NewGuid().ToString("N").Substring(16);
        }

        /// <summary>Renombra los elementos propios de un submenú, porque Windows los ordena por el nombre de su clave.</summary>
        private static bool SaveSubmenuOrder(IDictionary<MenuEditorMode, ObservableCollection<MenuEntry>> entriesByMode, Func<string, bool> includes)
        {
            var entries = entriesByMode.Values.SelectMany(Descendants).ToList();
            var reviewed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool changed = false;

            // Los submenús interiores van primero para que las rutas pendientes sigan siendo válidas.
            foreach (var menu in entries.AsEnumerable().Reverse().Where(entry => entry.Children.Count > 1))
            {
                // Los que todavía no se han guardado se colocarán al guardarlos.
                var children = menu.Children.Select(child => child.RegistryMetadata?.Locations.FirstOrDefault()).Where(location => location != null).ToList();
                if (children.Count < 2 || children.Any(location => !location.IsLegacyShellEd || !location.HasCurrentUser || location.HasLocalMachine)) continue;

                string scope = children[0].ScopePath;
                if (!includes(scope)) continue;
                var names = children.Select(location => location.KeyName).ToList();
                if (!reviewed.Add(scope) || names.SequenceEqual(names.OrderBy(name => name, StringComparer.OrdinalIgnoreCase))) continue;

                using var parent = Registry.CurrentUser.OpenSubKey(ClassesPath + scope, true);
                if (parent == null) continue;
                var renamed = new List<string>();
                foreach (string name in names)
                {
                    string newName = CreateKeyName();
                    string oldPath = scope + "\\" + name;
                    string newPath = scope + "\\" + newName;
                    using (var source = parent.OpenSubKey(name))
                    using (var target = parent.CreateSubKey(newName))
                    {
                        RestoreSnapshot(target, SnapshotKey(source));
                        UpdateSubmenuReferences(target, oldPath, newPath);
                    }
                    parent.DeleteSubKeyTree(name);
                    renamed.Add(newName);

                    foreach (var location in entries.Where(entry => entry.RegistryMetadata != null).SelectMany(entry => entry.RegistryMetadata.Locations))
                    {
                        if (location.ScopePath.Equals(scope, StringComparison.OrdinalIgnoreCase)
                            && location.KeyName.Equals(name, StringComparison.OrdinalIgnoreCase))
                        {
                            location.KeyName = newName;
                        }
                        else if (location.ScopePath.StartsWith(oldPath + "\\", StringComparison.OrdinalIgnoreCase))
                        {
                            location.ScopePath = newPath + location.ScopePath.Substring(oldPath.Length);
                        }
                    }
                }
                parent.SetValue("", string.Join(",", renamed), RegistryValueKind.String);
                changed = true;
            }
            return changed;
        }

        private static void UpdateSubmenuReferences(RegistryKey key, string oldPath, string newPath)
        {
            if (key.GetValue(SubmenuReferenceValue) is string path && (path + "\\").StartsWith(oldPath + "\\", StringComparison.OrdinalIgnoreCase))
            {
                key.SetValue(SubmenuReferenceValue, newPath + path.Substring(oldPath.Length), RegistryValueKind.String);
            }
            foreach (string name in key.GetSubKeyNames())
            {
                using var child = key.OpenSubKey(name, true);
                UpdateSubmenuReferences(child, oldPath, newPath);
            }
        }

        private static string[] SplitOrder(string order)
        {
            return (order ?? String.Empty).Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>Indica si el ámbito ya tiene un verbo que Windows usa como acción predeterminada.</summary>
        private static bool HasDefaultVerb(RegistryKey scope, string[] names, string registered)
        {
            string verb = SplitOrder(registered).FirstOrDefault() ?? "open";
            if (!names.Contains(verb, StringComparer.OrdinalIgnoreCase)) return false;
            using var key = scope.OpenSubKey(verb);
            return key?.GetValue(NeverDefaultValue) == null;
        }

        /// <summary>Evita que Windows use la primera entrada ordenada como acción del doble clic.</summary>
        private static void PreventDefaultAction(RegistryKey source, string scope, IEnumerable<string> names)
        {
            foreach (string name in names)
            {
                using (var key = source.OpenSubKey(name))
                {
                    if (key == null || key.GetValue(NeverDefaultValue) != null) continue;
                }

                using var target = Registry.CurrentUser.CreateSubKey(ClassesPath + scope + "\\" + name);
                target.SetValue(NeverDefaultValue, String.Empty, RegistryValueKind.String);
            }
        }

        /// <summary>Indica si el primer verbo del ámbito puede ser la acción del doble clic.</summary>
        private static bool HasDefaultAction(string scope)
        {
            return !scope.Equals(@"Directory\Background\shell", StringComparison.OrdinalIgnoreCase)
                && !scope.Equals(DesktopScope, StringComparison.OrdinalIgnoreCase)
                && scope.IndexOf(@"\shell\", StringComparison.OrdinalIgnoreCase) < 0;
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
