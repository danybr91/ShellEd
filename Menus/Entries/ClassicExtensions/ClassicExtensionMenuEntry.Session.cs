using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace ShellEd
{
    public sealed partial class ClassicExtensionMenuEntry
    {
        internal sealed class Session
        {
            private const string Blocked = @"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";
            private const string Owned = @"Software\ShellEd\BlockedHandlers";
            private readonly Dictionary<string, ClassicExtensionMenuEntry> pending = new(StringComparer.OrdinalIgnoreCase);

            private static IEnumerable<string> GetScopes(MenuEditorMode mode, bool desktop, string? extension)
            {
                if (mode == MenuEditorMode.Background)
                {
                    yield return desktop ? "DesktopBackground" : @"Directory\Background";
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

            [DllImport("shell32.dll")]
            private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

            public IList<ClassicExtensionMenuEntry> Load(MenuEditorMode mode, bool desktop, string? extension)
            {
                var handlers = new List<ClassicExtensionMenuEntry>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using var blocked = Registry.CurrentUser.OpenSubKey(Blocked);
                using var owned = Registry.CurrentUser.OpenSubKey(Owned);
                using var machineBlocked = Registry.LocalMachine.OpenSubKey(Blocked);
                foreach (string scope in GetScopes(mode, desktop, extension))
                {
                    using var registrations = Registry.ClassesRoot.OpenSubKey(scope + @"\shellex\ContextMenuHandlers");
                    if (registrations == null)
                    {
                        continue;
                    }

                    foreach (string name in registrations.GetSubKeyNames())
                    {
                        using var key = registrations.OpenSubKey(name);
                        // Windows también admite el CLSID como nombre de clave.
                        string? id = key?.GetValue("") as string ?? name;
                        if (!Guid.TryParse(id, out Guid guid) || !ExternalCommandMenuEntry.IsExternalHandler(id))
                        {
                            continue;
                        }

                        id = guid.ToString("B");
                        if (!seen.Add(id) || machineBlocked?.GetValue(id) != null)
                        {
                            continue;
                        }

                        bool hidden = blocked?.GetValue(id) != null;
                        if (hidden && owned?.GetValue(id) == null)
                        {
                            continue;
                        }

                        using var cls = Registry.ClassesRoot.OpenSubKey(@"CLSID\" + id);
                        string title = cls?.GetValue("") as string ?? name;
                        var handler = new ClassicExtensionMenuEntry(id, title, scope, id, hidden);
                        if (pending.TryGetValue(id, out var change))
                        {
                            handler.Hide = change.Hide;
                        }
                        handlers.Add(handler);
                    }
                }
                return handlers;
            }

            public void Stage(IEnumerable<ClassicExtensionMenuEntry> handlers, UndoRedoService history)
            {
                var changes = handlers.Where(h => h.Hide != (pending.GetValueOrDefault(h.Path)?.Hide ?? h.Hidden)).ToList();
                if (changes.Count == 0)
                {
                    return;
                }

                var before = changes.Select(h => new ClassicExtensionMenuEntry(h.Path, h.Name, h.Scope, h.ClassId, h.Hidden)
                    { Hide = !h.Hide }).ToList();
                Apply(changes);
                history.Record(() => Apply(before), () => Apply(changes));
            }

            private void Apply(IEnumerable<ClassicExtensionMenuEntry> changes)
            {
                foreach (var change in changes)
                {
                    if (change.Hide == change.Hidden)
                    {
                        pending.Remove(change.Path);
                    }
                    else
                    {
                        pending[change.Path] = change;
                    }
                }
            }

            public void Reset() => pending.Clear();

            public bool Save()
            {
                if (pending.Count == 0)
                {
                    return false;
                }

                using var blocked = Registry.CurrentUser.CreateSubKey(Blocked);
                using var owned = Registry.CurrentUser.CreateSubKey(Owned);
                foreach (var change in pending.Values.ToList())
                {
                    bool hidden = blocked.GetValue(change.ClassId) != null;
                    if (hidden != change.Hidden || (hidden && owned.GetValue(change.ClassId) == null))
                    {
                        throw new InvalidOperationException("La extensión ha cambiado. Restablece la vista.");
                    }

                    if (change.Hide)
                    {
                        owned.SetValue(change.ClassId, 1, RegistryValueKind.DWord);
                        try
                        {
                            blocked.SetValue(change.ClassId, string.Empty, RegistryValueKind.String);
                        }
                        catch
                        {
                            owned.DeleteValue(change.ClassId, false);
                            throw;
                        }
                    }
                    else
                    {
                        blocked.DeleteValue(change.ClassId);
                        owned.DeleteValue(change.ClassId, false);
                    }
                    pending.Remove(change.Path);
                }

                const int ShcneAssocChanged = 0x08000000;
                SHChangeNotify(ShcneAssocChanged, 0, IntPtr.Zero, IntPtr.Zero);
                return true;
            }
        }
    }
}
