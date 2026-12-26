using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Security;

namespace ShellEd
{
    internal static class WindowsMenuSupport
    {
        /// <summary>Componentes del menú moderno: Windows usa el clásico si el usuario anula cualquiera de ellos.</summary>
        private static readonly string[] MenuComponents =
        {
            "{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}",
            "{51668040-5e31-4023-bbe3-149163bd80f1}"
        };

        private const string ClassesPath = @"Software\Classes\CLSID\";

        public static bool UsesModernMenu()
        {
            if (!SupportsModernMenu()) return false;

            try
            {
                foreach (string component in MenuComponents)
                {
                    string server = @"HKEY_CURRENT_USER\" + ClassesPath + component + @"\InprocServer32";
                    if (Registry.GetValue(server, "", null) is string { Length: 0 }) return false;
                }
                return true;
            }
            catch (Exception error) when (error is SecurityException || error is UnauthorizedAccessException)
            {
                return true;
            }
        }

        /// <summary>Elige el menú contextual de este usuario. El Explorador lo aplica al reiniciarse.</summary>
        public static void SetUsesModernMenu(bool modern)
        {
            foreach (string component in MenuComponents)
            {
                string path = ClassesPath + component;
                using RegistryKey server = Registry.CurrentUser.OpenSubKey(path + @"\InprocServer32");
                object current = server?.GetValue("");
                if (modern)
                {
                    if (current is string { Length: 0 }) Registry.CurrentUser.DeleteSubKeyTree(path, false);
                }
                else if (current == null)
                {
                    using RegistryKey created = Registry.CurrentUser.CreateSubKey(path + @"\InprocServer32");
                    created.SetValue("", "", RegistryValueKind.String);
                }
            }

            if (UsesModernMenu() != modern) throw new InvalidOperationException("Windows no ha aceptado el cambio de menú.");
        }

        /// <summary>Claves que se borrarían al activar el menú moderno y que guardan algo más que el ajuste del menú clásico.</summary>
        public static IList<string> FindUnexpectedOverrides()
        {
            var paths = new List<string>();
            foreach (string component in MenuComponents)
            {
                using RegistryKey key = Registry.CurrentUser.OpenSubKey(ClassesPath + component);
                using RegistryKey server = key?.OpenSubKey("InprocServer32");
                if (server?.GetValue("") is not string { Length: 0 }) continue;
                if (key.SubKeyCount > 1 || key.ValueCount > 0 || server.SubKeyCount > 0 || server.ValueCount > 1) paths.Add(key.Name);
            }
            return paths;
        }

        public static bool SupportsModernMenu()
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return false;

            try
            {
                return string.Equals(Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\ProductOptions",
                    "ProductType", null) as string, "WinNT", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception error) when (error is SecurityException || error is UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
