using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace ShellEd
{
    public sealed partial class ExtensionMenuEntry
    {
        /// <summary>
        /// Muestra u oculta extensiones sin modificar su registro para todo el equipo. Las clásicas se anulan con una
        /// clave de usuario en su ámbito; las modernas y las registradas solo por CLSID se bloquean completas.
        /// </summary>
        internal sealed class Session
        {
            private const string ClassesPath = @"Software\Classes\";
            private const string Blocked = @"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";
            private const string Owned = @"Software\ShellEd\BlockedHandlers";
            private const string Marker = "ShellEdHidden";
            private const string DisabledClass = "{00000000-0000-0000-0000-000000000000}";

            private static readonly Dictionary<string, string> WindowsNames = new(StringComparer.OrdinalIgnoreCase)
            {
                ["{09799afb-ad67-11d1-abcd-00c04fc30936}"] = "Abrir con",
                ["{09a47860-11b0-4da5-afa5-26d86198a780}"] = "Examinar con Microsoft Defender",
                ["{0bf754aa-c967-445c-ab3d-d8fda9bae7ef}"] = "Siguiente fondo de escritorio",
                ["{3dad6c5d-2167-4cae-9914-f99e41c12cfa}"] = "Incluir en biblioteca",
                ["{470c0ebd-5d73-4d58-9ced-e91e22e23282}"] = "Anclar a Inicio",
                ["{474c98ee-cf3d-41f5-80e3-4aab0ab04301}"] = "Archivos sin conexión",
                ["{596ab062-b4d2-4215-9f74-e9109b0a8153}"] = "Restaurar versiones anteriores",
                ["{7ba4c740-9e81-11cf-99d3-00aa004ae837}"] = "Enviar a",
                ["{a470f8cf-a1e8-4f65-8335-227475aa5c46}"] = "Cifrado de archivos",
                ["{d969a300-e7ff-11d0-a93b-00a0c90f2719}"] = "Nuevo",
                ["{e2bf9676-5f8f-435c-97eb-11607a5bedf7}"] = "Compartir",
                ["{e61bf828-5e63-4287-bef1-60b1a4fde0e3}"] = "Carpetas de trabajo",
                ["{f3d06e7c-1e45-4a26-847e-f9fcdee59be0}"] = "Copiar como ruta de acceso",
                ["{f81e9010-6ea4-11ce-a7ff-00aa003ca9f6}"] = "Conceder acceso a"
            };

            private readonly Dictionary<string, bool> pending = new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, MenuEntry> menuItems = new(StringComparer.OrdinalIgnoreCase);

            [DllImport("shell32.dll")]
            private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

            /// <summary>Avisa de que ha cambiado lo que se mostrará en la vista previa.</summary>
            public event Action Changed;

            private static IEnumerable<string> GetScopes(MenuEditorMode mode, bool desktop, string? extension)
            {
                if (mode == MenuEditorMode.Background)
                {
                    // El Escritorio combina su propio ámbito con el fondo de las carpetas.
                    if (desktop) yield return "DesktopBackground";
                    yield return @"Directory\Background";
                    yield break;
                }

                yield return "AllFileSystemObjects";
                if (mode == MenuEditorMode.Folder)
                {
                    yield return "Directory";
                    yield return "Folder";
                    yield break;
                }

                yield return "*";
                if (extension != null)
                {
                    foreach (string scope in ExternalCommandMenuEntry.GetScopes(extension))
                    {
                        yield return scope;
                    }
                }
            }

            public IList<ExtensionMenuEntry> LoadClassic(MenuEditorMode mode, bool desktop, string? extension)
            {
                var handlers = new Dictionary<string, ExtensionMenuEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (string scope in GetScopes(mode, desktop, extension).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    string path = scope + @"\shellex\ContextMenuHandlers";
                    using var registrations = Registry.ClassesRoot.OpenSubKey(path);
                    foreach (string name in registrations?.GetSubKeyNames() ?? Array.Empty<string>())
                    {
                        AddRegistration(handlers, path + "\\" + name, name, DescribeScope(scope));
                    }
                }
                return Sort(handlers.Values);
            }

            public IList<ExtensionMenuEntry> LoadModern(IEnumerable<ModernMenuEntry> entries)
            {
                var handlers = new List<ExtensionMenuEntry>();
                foreach (var group in entries.GroupBy(entry => entry.ClassId, StringComparer.OrdinalIgnoreCase))
                {
                    if (IsBlockedForMachine(group.Key)) continue;
                    var types = group.Select(entry => entry.ItemType).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    string scope = string.Join(", ", types.Take(3).Select(DescribeScope).Distinct())
                        + (types.Count > 3 ? $" y {types.Count - 3} más" : string.Empty);
                    var first = group.First();
                    var handler = new ExtensionMenuEntry(group.Key, GetModernName(first), first.Package, scope, IsHidden(group.Key));
                    handler.Targets.Add(group.Key);
                    names[group.Key] = handler.Name;
                    handlers.Add(handler);
                }
                return Sort(handlers);
            }

            private void AddRegistration(IDictionary<string, ExtensionMenuEntry> handlers, string path, string name, string scope)
            {
                bool isOverride = IsOverridden(path);
                using var key = isOverride ? Registry.LocalMachine.OpenSubKey(ClassesPath + path) : Registry.ClassesRoot.OpenSubKey(path);
                bool namedByClass = Guid.TryParse(name, out Guid nameClass);
                // Windows también admite el CLSID como nombre de clave.
                if (key == null || (!Guid.TryParse(key.GetValue("") as string, out Guid guid) && !namedByClass)) return;
                string id = (guid == Guid.Empty ? nameClass : guid).ToString("B");

                using var server = Registry.ClassesRoot.OpenSubKey(@"CLSID\" + id + @"\InprocServer32");
                string? library = server?.GetValue("") as string;
                if (string.IsNullOrWhiteSpace(library) || IsBlockedForMachine(id)) return;

                bool canOverride = !namedByClass && (isOverride || !ExistsForUser(path));
                // Windows no aplica el bloqueo por CLSID a las extensiones incluidas en shell32.
                if (!canOverride && library.EndsWith("shell32.dll", StringComparison.OrdinalIgnoreCase)) return;

                string target = canOverride ? path : id;
                bool hidden = IsHidden(target) || IsHidden(id);
                names[target] = GetClassicName(id, name, namedByClass);
                if (handlers.TryGetValue(id, out var handler))
                {
                    if (!handler.Targets.Contains(target, StringComparer.OrdinalIgnoreCase)) handler.AddTarget(target, scope, hidden);
                    return;
                }

                bool external = ExternalCommandMenuEntry.IsExternalHandler(id);
                handler = new ExtensionMenuEntry(id, GetClassicName(id, name, namedByClass),
                    external ? "Otro programa" : "Windows", scope, hidden) { IsWindows = !external };
                handler.Targets.Add(target);
                handlers.Add(id, handler);
            }

            private static string GetClassicName(string id, string keyName, bool namedByClass)
            {
                if (WindowsNames.TryGetValue(id, out string known)) return known;
                if (!namedByClass) return keyName;
                using var cls = Registry.ClassesRoot.OpenSubKey(@"CLSID\" + id);
                return cls?.GetValue("") is string title && title.Length > 0 ? title : keyName;
            }

            private string GetModernName(ModernMenuEntry entry)
            {
                if (menuItems.TryGetValue(entry.ClassId, out var item)) return item.Name;
                using var owned = Registry.CurrentUser.OpenSubKey(Owned);
                return owned?.GetValue(entry.ClassId) as string ?? FormatIdentifier(entry.Name);
            }

            /// <summary>Separa las palabras de un identificador para que se pueda leer como un título.</summary>
            private static string FormatIdentifier(string identifier)
            {
                string words = Regex.Replace(identifier, @"([A-Z]+)([A-Z][a-z])", "$1 $2");
                return Regex.Replace(words, @"([a-z0-9])([A-Z])", "$1 $2");
            }

            private static string DescribeScope(string scope)
            {
                switch (scope.ToUpperInvariant())
                {
                    case "*": return "Archivos";
                    case "ALLFILESYSTEMOBJECTS": return "Archivos y carpetas";
                    case "DIRECTORY":
                    case "FOLDER": return "Carpetas";
                    case @"DIRECTORY\BACKGROUND": return "Fondo";
                    case "DESKTOPBACKGROUND": return "Escritorio";
                    default: return scope.Split('\\').Last();
                }
            }

            private static IList<ExtensionMenuEntry> Sort(IEnumerable<ExtensionMenuEntry> handlers)
            {
                return handlers.OrderBy(handler => handler.IsWindows)
                    .ThenBy(handler => handler.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }

            private static bool IsPath(string target) => target.Contains('\\');

            private static bool ExistsForUser(string path)
            {
                using var key = Registry.CurrentUser.OpenSubKey(ClassesPath + path);
                return key != null;
            }

            private static bool IsOverridden(string path)
            {
                using var key = Registry.CurrentUser.OpenSubKey(ClassesPath + path);
                return key?.GetValue(Marker) is 1;
            }

            private static bool IsBlockedForMachine(string id)
            {
                using var key = Registry.LocalMachine.OpenSubKey(Blocked);
                return key?.GetValue(id) != null;
            }

            private static bool IsHiddenInRegistry(string target)
            {
                if (IsPath(target)) return IsOverridden(target);
                using var key = Registry.CurrentUser.OpenSubKey(Blocked);
                return key?.GetValue(target) != null;
            }

            /// <summary>Indica si quedará oculta, contando los cambios sin guardar.</summary>
            public bool IsHidden(string target) => pending.TryGetValue(target, out bool hide) ? hide : IsHiddenInRegistry(target);

            /// <summary>
            /// Extensiones visibles del submenú «Extensiones de aplicaciones», con el título y el icono que muestra Windows.
            /// Primero van las registradas para todos los elementos y después las de un tipo concreto, por paquete.
            /// </summary>
            public IList<ModernMenuEntry> GetModernPreview(IEnumerable<ModernMenuEntry> entries)
            {
                return entries.Where(entry => !IsHidden(entry.ClassId) && !IsBlockedForMachine(entry.ClassId))
                    .OrderBy(entry => entry.ItemType.StartsWith('.'))
                    .ThenBy(entry => entry.Package, StringComparer.OrdinalIgnoreCase)
                    .DistinctBy(entry => entry.ClassId, StringComparer.OrdinalIgnoreCase)
                    .Select(entry => new ModernMenuEntry(entry.Package, GetModernName(entry), entry.ItemType, entry.ClassId, entry.Family)
                    {
                        DisplayIcon = menuItems.TryGetValue(entry.ClassId, out var item) ? item.DisplayIcon : null
                    }).ToList();
            }

            /// <summary>Guarda el título y el icono reales de las extensiones modernas que aparecen en el menú.</summary>
            public void RememberTitles(IEnumerable<MenuEntry> entries)
            {
                foreach (var entry in entries)
                {
                    if (!string.IsNullOrWhiteSpace(entry.Name) && Guid.TryParse(entry.Verb, out Guid id))
                    {
                        menuItems[id.ToString("B")] = entry;
                    }
                }
            }

            /// <summary>Indica si la vista previa debe omitir una entrada que Windows todavía devuelve.</summary>
            public bool IsHiddenEntry(MenuEntry entry, MenuEditorMode mode, bool desktop, string? extension)
            {
                if (entry is not WindowsMenuEntry || entry.IsSeparator) return false;
                if (Guid.TryParse(entry.Verb, out Guid id)) return IsHidden(id.ToString("B"));

                // Windows añade puntos suspensivos a algunos títulos, como el de Microsoft Defender.
                string title = entry.Name?.TrimEnd('.', '…') ?? string.Empty;
                var targets = names.Where(item => item.Value.TrimEnd('.', '…').Equals(title, StringComparison.CurrentCultureIgnoreCase))
                    .Select(item => item.Key).ToList();
                if (targets.Any(target => !IsPath(target) && IsHidden(target))) return true;

                // Una extensión puede ocultarse en unos elementos y conservarse en otros.
                var paths = GetScopes(mode, desktop, extension)
                    .Select(scope => scope + @"\shellex\ContextMenuHandlers\").ToList();
                var current = targets.Where(target => paths.Any(path => target.StartsWith(path, StringComparison.OrdinalIgnoreCase))).ToList();
                return current.Count > 0 && current.All(IsHidden);
            }

            public void Stage(IEnumerable<ExtensionMenuEntry> handlers, UndoRedoService history)
            {
                var before = new List<(string Target, string Name, bool Hide)>();
                var after = new List<(string Target, string Name, bool Hide)>();
                foreach (var handler in handlers.Where(handler => handler.Hide != handler.Hidden))
                {
                    // Al mostrarla también se retira el bloqueo completo que pudiera tener.
                    var targets = handler.Hide ? handler.Targets : handler.Targets.Append(handler.ClassId);
                    foreach (string target in targets.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        before.Add((target, handler.Name, IsHidden(target)));
                        after.Add((target, handler.Name, handler.Hide));
                    }
                }

                if (after.Count == 0) return;
                Apply(after);
                string text = names[after[0].Target];
                bool isSingle = after.All(item => item.Name == text) && !string.IsNullOrWhiteSpace(text);
                history.Record(isSingle ? $"Extensión «{text}» " + (after[0].Hide ? "ocultada" : "mostrada") : "Extensiones cambiadas",
                    () => Apply(before), () => Apply(after), owner: this);
            }

            private void Apply(IEnumerable<(string Target, string Name, bool Hide)> changes)
            {
                foreach (var (target, name, hide) in changes)
                {
                    names[target] = name;
                    if (hide == IsHiddenInRegistry(target)) pending.Remove(target);
                    else pending[target] = hide;
                }
                Changed?.Invoke();
            }

            public void Reset() => pending.Clear();

            /// <summary>Extensiones con cambios sin guardar.</summary>
            public int PendingCount => pending.Keys.Select(target => names.GetValueOrDefault(target) ?? target).Distinct().Count();

            /// <summary>Guarda los cambios e indica si el Explorador debe reiniciarse para aplicarlos.</summary>
            public bool Save(out bool needsRestart)
            {
                needsRestart = false;
                if (pending.Count == 0) return false;

                foreach (var (target, hide) in pending.ToList())
                {
                    if (IsPath(target))
                    {
                        if (hide) Override(target);
                        else RemoveOverride(target);
                    }
                    else
                    {
                        SetBlocked(target, hide);
                        needsRestart = true;
                    }
                    pending.Remove(target);
                }

                const int ShcneAssocChanged = 0x08000000;
                SHChangeNotify(ShcneAssocChanged, 0, IntPtr.Zero, IntPtr.Zero);
                return true;
            }

            private static void Override(string path)
            {
                if (ExistsForUser(path))
                {
                    throw new InvalidOperationException("La extensión ha cambiado fuera de ShellEd. Pulsa «Refrescar» e inténtalo de nuevo.");
                }

                using var key = Registry.CurrentUser.CreateSubKey(ClassesPath + path);
                key.SetValue(Marker, 1, RegistryValueKind.DWord);
                key.SetValue("", DisabledClass, RegistryValueKind.String);
            }

            private static void RemoveOverride(string path)
            {
                if (!IsOverridden(path)) return;
                using (var key = Registry.CurrentUser.OpenSubKey(ClassesPath + path, true))
                {
                    key.DeleteValue("", false);
                    key.DeleteValue(Marker, false);
                }

                // Retira la clave y las superiores solo si han quedado vacías.
                while (path.Length > 0)
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(ClassesPath + path))
                    {
                        if (key == null || key.ValueCount > 0 || key.SubKeyCount > 0) return;
                    }
                    Registry.CurrentUser.DeleteSubKey(ClassesPath + path, false);
                    path = path.Contains('\\') ? path.Substring(0, path.LastIndexOf('\\')) : string.Empty;
                }
            }

            private void SetBlocked(string id, bool hide)
            {
                using var blocked = Registry.CurrentUser.CreateSubKey(Blocked);
                using var owned = Registry.CurrentUser.CreateSubKey(Owned);
                if (hide)
                {
                    owned.SetValue(id, names.GetValueOrDefault(id) ?? id, RegistryValueKind.String);
                    blocked.SetValue(id, string.Empty, RegistryValueKind.String);
                }
                else
                {
                    blocked.DeleteValue(id, false);
                    owned.DeleteValue(id, false);
                }
            }
        }
    }
}
