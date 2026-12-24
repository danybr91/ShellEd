using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ShellEd
{
    public sealed partial class ExternalCommandMenuEntry
    {
        private const string Marker = "ShellEdHidden";
        private const string OverrideMarker = "ShellEdOverride";
        private const string Disabled = "LegacyDisable";

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern int AssocQueryString(uint flags, uint query, string association,
            string? extra, StringBuilder result, ref uint length);

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

        private static IEnumerable<string> GetMenuScopes(MenuEditorMode mode, bool desktop, string? extension)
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
                foreach (string scope in GetScopes(extension))
                {
                    yield return scope;
                }
            }
        }

        internal static IEnumerable<string> GetScopes(string extension)
        {
            const uint AssocStrProgId = 20;
            var id = new StringBuilder(512);
            uint length = (uint)id.Capacity;
            if (AssocQueryString(0, AssocStrProgId, extension, null, id, ref length) == 0)
            {
                string progId = id.ToString();
                if (progId.Length > 0 && (!progId.Contains('\\')
                    || (progId.StartsWith(@"Applications\", StringComparison.OrdinalIgnoreCase)
                        && progId.Count(c => c == '\\') == 1)))
                {
                    yield return progId;
                }
            }

            yield return @"SystemFileAssociations\" + extension;
            using var fileType = Registry.ClassesRoot.OpenSubKey(extension);
            if (fileType?.GetValue("PerceivedType") is string type && type.Length > 0 && !type.Contains('\\'))
            {
                yield return @"SystemFileAssociations\" + type;
            }
        }
        private static bool IsExternalVerb(RegistryKey key)
        {
            using var command = key.OpenSubKey("command");
            return IsExternalCommand(command?.GetValue("") as string)
                || IsExternalHandler(command?.GetValue("DelegateExecute") as string
                    ?? key.GetValue("ExplorerCommandHandler") as string);
        }

        internal static bool IsExternalHandler(string? id)
        {
            if (!Guid.TryParse(id, out Guid clsid))
            {
                return false;
            }

            using var server = Registry.ClassesRoot.OpenSubKey(@"CLSID\" + clsid.ToString("B") + @"\InprocServer32");
            return IsExternalFile(server?.GetValue("") as string);
        }

        private static bool IsExternalCommand(string? command)
        {
            if (string.IsNullOrWhiteSpace(command))
            {
                return false;
            }

            string value = Environment.ExpandEnvironmentVariables(command).TrimStart();
            if (value.Length == 0)
            {
                return false;
            }
            int end = value[0] == '"' ? value.IndexOf('"', 1) : value.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (end < 0)
            {
                return false;
            }

            string path = value[0] == '"' ? value.Substring(1, end - 1) : value.Substring(0, end + 4);
            return IsExternalFile(path);
        }

        private static bool IsExternalFile(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            path = Environment.ExpandEnvironmentVariables(path).Trim('"');
            if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
            {
                return false;
            }

            string windows = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows))
                .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (Path.GetFullPath(path).StartsWith(windows, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                string? company = FileVersionInfo.GetVersionInfo(path).CompanyName;
                return !string.IsNullOrWhiteSpace(company)
                    && !company.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);
            }
            catch (IOException)
            {
                return false;
            }
        }

        internal sealed class Session
        {
            private readonly Dictionary<string, CommandVisibility> settings = new(StringComparer.OrdinalIgnoreCase);
            internal void Attach(IList<MenuEntry> entries, MenuEditorMode mode, bool desktop, string? extension, bool global, bool extended)
            {
                var scopes = GetMenuScopes(mode, desktop, extension).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var verbs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (string scope in scopes)
                {
                    using var shell = Registry.ClassesRoot.OpenSubKey(scope + @"\shell");
                    if (shell == null) continue;
                    foreach (string verb in shell.GetSubKeyNames())
                    {
                        verbs.TryGetValue(verb, out int count);
                        verbs[verb] = count + 1;
                    }
                }

                foreach (string scope in scopes)
                {
                    AttachScope(entries, scope, global, extended, verbs);
                }
            }

            private void AttachScope(IList<MenuEntry> entries, string scope, bool global, bool extended, Dictionary<string, int> verbs)
            {
                string path = scope + @"\shell";
                using var shell = Registry.ClassesRoot.OpenSubKey(path);
                if (shell == null)
                {
                    return;
                }

                foreach (string verb in shell.GetSubKeyNames())
                {
                    string relative = path + "\\" + verb;
                    using var key = shell.OpenSubKey(verb);
                    if (key == null || (!extended && key.GetValue("Extended") != null))
                    {
                        continue;
                    }

                    using var target = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + relative);
                    bool windowsHidden = target?.GetValue(Marker) is 2 && target.GetValue("ProgrammaticAccessOnly") != null;
                    bool hidden = windowsHidden || (target?.GetValue(Marker) is 1 && target.GetValue(Disabled) is "");
                    if (verbs[verb] != 1)
                    {
                        continue;
                    }

                    var matches = entries.Where(e => e is WindowsMenuEntry && !e.IsSeparator
                        && string.Equals(e.Verb, verb, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (matches.Count > 1)
                    {
                        continue;
                    }
                    var entry = matches.SingleOrDefault();
                    if (hidden && entry == null)
                    {
                        string? name = key.GetValue("MUIVerb") as string ?? key.GetValue("") as string;
                        entry = new WindowsMenuEntry { Name = ShellDisplayResolver.ResolveName(name ?? string.Empty, verb),
                            Verb = verb };
                        entries.Add(entry);
                    }

                    if (entry == null || entry.Origin != null)
                    {
                        continue;
                    }

                    bool windowsVerb = windowsHidden || (!hidden && !IsExternalVerb(key) && WindowsMenuEntry.IsRegisteredVerb(key));
                    if (!hidden)
                    {
                        bool registered = IsExternalVerb(key) || windowsVerb;
                        if (!registered || (target != null && target.GetValue(OverrideMarker) is not 1)
                            || target?.GetValue(Marker) != null || entry.IsDefault || entry.IsMenu
                            || (windowsVerb && !WindowsMenuEntry.CanManageVerb(entry, verb, shell.GetValue("") as string))
                            || (!windowsVerb && (verb.Equals("open", StringComparison.OrdinalIgnoreCase)
                                || verb.Equals(shell.GetValue("") as string, StringComparison.OrdinalIgnoreCase)))
                            || key.GetValue(Disabled) != null || key.GetValue("ProgrammaticAccessOnly") != null
                            || (windowsVerb && target != null))
                        {
                            continue;
                        }
                    }

                    entry.Origin = @"HKEY_CLASSES_ROOT\" + relative;
                    if (!settings.TryGetValue(relative, out var setting))
                    {
                        using var machine = Registry.LocalMachine.OpenSubKey(@"Software\Classes\" + relative);
                        // Si Mayús está definido para todo el equipo, solo un administrador puede quitarlo.
                        bool canChangeExtended = global || machine?.GetValue("Extended") == null;
                        setting = new CommandVisibility(relative, hidden, key.GetValue("Extended") != null,
                            !windowsVerb && canChangeExtended, target?.GetValue("Position") as string, windowsVerb);
                        settings.Add(relative, setting);
                    }
                    if (setting.IsWindowsVerb)
                    {
                        entry.VisibilitySetting = setting;
                        entry.IsExtended = setting.IsExtended;
                        continue;
                    }
                    var external = new ExternalCommandMenuEntry(entry, setting);
                    entries[entries.IndexOf(entry)] = external;
                    if (!extended && setting.IsExtended)
                    {
                        entries.Remove(external);
                    }
                }
            }

            internal void Reset() => settings.Clear();

            private static void SaveWindowsVisibility(CommandVisibility setting)
            {
                string path = @"Software\Classes\" + setting.Path;
                using var source = Registry.ClassesRoot.OpenSubKey(setting.Path);
                using var existing = Registry.CurrentUser.OpenSubKey(path, true);
                bool owned = existing?.GetValue(Marker) is 2 && existing.GetValue("ProgrammaticAccessOnly") is string;
                if (source == null || !WindowsMenuEntry.IsRegisteredVerb(source) || owned != setting.OriginalHidden
                    || (existing != null && !owned) || (!owned && source.GetValue("ProgrammaticAccessOnly") != null))
                {
                    throw new InvalidOperationException("La entrada de Windows ha cambiado fuera de ShellEd. Pulsa «Refrescar» e inténtalo de nuevo.");
                }

                if (setting.IsHidden)
                {
                    using var key = Registry.CurrentUser.CreateSubKey(path);
                    key.SetValue(Marker, 2, RegistryValueKind.DWord);
                    key.SetValue("ProgrammaticAccessOnly", string.Empty, RegistryValueKind.String);
                }
                else if (owned)
                {
                    existing.DeleteValue("ProgrammaticAccessOnly", false);
                    existing.DeleteValue(Marker, false);
                    if (existing.ValueCount == 0 && existing.SubKeyCount == 0)
                    {
                        existing.Dispose();
                        Registry.CurrentUser.DeleteSubKey(path, false);
                    }
                }
                setting.OriginalHidden = setting.IsHidden;
            }

            private static void RemoveMachineExtended(string path)
            {
                using (var machine = Registry.LocalMachine.OpenSubKey(path))
                {
                    if (machine?.GetValue("Extended") == null) return;
                }

                using var writable = Registry.LocalMachine.OpenSubKey(path, true);
                writable?.DeleteValue("Extended", false);
            }

            /// <summary>Ajustes con cambios sin guardar.</summary>
            internal IList<CommandVisibility> Pending => settings.Values.Where(setting => setting.Changed).ToList();

            /// <summary>Guarda estos ajustes. Si uno falla, anota su error y sigue con los demás.</summary>
            internal bool Save(IEnumerable<CommandVisibility> pending, IDictionary<CommandVisibility, string> errors)
            {
                bool changed = false;
                foreach (var setting in pending)
                {
                    try
                    {
                        if (setting.IsWindowsVerb) SaveWindowsVisibility(setting);
                        else SaveVisibility(setting);
                        changed = true;
                    }
                    catch (Exception error)
                    {
                        errors[setting] = error.Message;
                    }
                }
                if (changed)
                {
                    SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
                }
                return changed;
            }

            private static void SaveVisibility(CommandVisibility setting)
            {
                string path = @"Software\Classes\" + setting.Path;
                using var source = Registry.ClassesRoot.OpenSubKey(setting.Path);
                using var existing = Registry.CurrentUser.OpenSubKey(path, true);
                bool owned = existing?.GetValue(Marker) is 1 && existing.GetValue(Disabled) is "";
                if (source == null || (!IsExternalVerb(source) && !(owned && !setting.IsHidden
                    && setting.IsExtended == setting.OriginalExtended && setting.Position == setting.OriginalPosition))
                    || owned != setting.OriginalHidden
                    || (existing != null && existing.GetValue(OverrideMarker) is not 1 && !owned)
                    || (!owned && (source.GetValue(Disabled) != null || existing?.GetValue(Marker) != null))
                    || (setting.IsExtended != setting.OriginalExtended && (!setting.CanChangeExtended
                        || (source.GetValue("Extended") != null) != setting.OriginalExtended))
                    || (setting.Position != setting.OriginalPosition && !Equals(existing?.GetValue("Position"), setting.OriginalPosition)))
                {
                    throw new InvalidOperationException("La entrada ha cambiado fuera de ShellEd. Pulsa «Refrescar» e inténtalo de nuevo.");
                }

                if (setting.IsExtended != setting.OriginalExtended && !setting.IsExtended)
                {
                    RemoveMachineExtended(path);
                }

                using var created = existing == null ? Registry.CurrentUser.CreateSubKey(path) : null;
                var key = existing ?? created!;
                key.SetValue(OverrideMarker, 1, RegistryValueKind.DWord);
                if (setting.IsExtended != setting.OriginalExtended)
                {
                    if (setting.IsExtended)
                    {
                        key.SetValue("Extended", string.Empty);
                    }
                    else
                    {
                        key.DeleteValue("Extended", false);
                    }
                    setting.OriginalExtended = setting.IsExtended;
                }

                if (setting.Position != setting.OriginalPosition)
                {
                    if (setting.Position == null)
                    {
                        key.DeleteValue("Position", false);
                    }
                    else
                    {
                        key.SetValue("Position", setting.Position);
                    }
                    setting.OriginalPosition = setting.Position;
                }

                if (setting.IsHidden != setting.OriginalHidden)
                {
                    if (setting.IsHidden)
                    {
                        key.SetValue(Marker, 1, RegistryValueKind.DWord);
                        try
                        {
                            key.SetValue(Disabled, string.Empty);
                        }
                        catch
                        {
                            key.DeleteValue(Marker, false);
                            throw;
                        }
                    }
                    else
                    {
                        key.DeleteValue(Disabled);
                        key.DeleteValue(Marker);
                    }
                    setting.OriginalHidden = setting.IsHidden;
                }
            }
        }
    }
}
