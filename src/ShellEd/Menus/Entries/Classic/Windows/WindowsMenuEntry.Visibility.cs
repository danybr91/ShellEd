using Microsoft.Win32;
using System;
using System.IO;

namespace ShellEd
{
    public sealed partial class WindowsMenuEntry
    {
        internal static bool IsRegisteredVerb(RegistryKey key)
        {
            using var command = key.OpenSubKey("command");
            string? id = command?.GetValue("DelegateExecute") as string
                ?? key.GetValue("ExplorerCommandHandler") as string;
            if (!Guid.TryParse(id, out Guid clsid)) return false;
            using var server = Registry.ClassesRoot.OpenSubKey(@"CLSID\" + clsid.ToString("B") + @"\InprocServer32");
            string? path = server?.GetValue("") as string;
            if (string.IsNullOrWhiteSpace(path)) return false;
            path = Environment.ExpandEnvironmentVariables(path).Trim('"');
            if (!Path.IsPathFullyQualified(path)) return false;
            string windows = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows))
                .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(windows, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool CanManageVerb(MenuEntry entry, string verb, string defaultVerb)
        {
            return !entry.IsDefault && !entry.IsMenu
                && !string.Equals(verb, "open", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(verb, defaultVerb, StringComparison.OrdinalIgnoreCase);
        }
    }
}
