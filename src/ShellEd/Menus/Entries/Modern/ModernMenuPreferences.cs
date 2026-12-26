using Microsoft.Win32;
using System;
using System.Security;

namespace ShellEd
{
    internal enum ModernPlacement
    {
        Unknown,
        MainMenu,
        Extensions
    }

    /// <summary>Entrada del menú moderno que sale en el menú principal o en «Extensiones de aplicaciones».</summary>
    internal interface IModernPlacement
    {
        /// <summary>Familia del paquete, con la que Windows guarda la elección.</summary>
        string Family { get; }
        ModernPlacement Placement { get; set; }
    }

    /// <summary>
    /// Lo que se elige en la Configuración de Windows, en Personalización > Menú contextual. Microsoft no documenta dónde
    /// lo guarda, así que un valor con otro formato se da por desconocido y no se cambia.
    /// </summary>
    internal static class ModernMenuPreferences
    {
        private const string Path = @"Software\Microsoft\Windows\CurrentVersion\Explorer\ContextMenu\Preferences\";
        private const string ExtensionsSubmenu = "ShowExtensions";
        private const string BackupPath = @"Software\ShellEd\ModernPlacement";

        /// <summary>Las versiones anteriores de Windows no tienen esta página ni separan las extensiones.</summary>
        public static bool IsSupported => ReadDefault(ExtensionsSubmenu) != null || Read(ExtensionsSubmenu) != null;

        /// <summary>Si está desactivado, las extensiones que no están en el menú principal no salen en ningún sitio.</summary>
        public static bool ShowsExtensions => IsShown(ExtensionsSubmenu, true);

        /// <summary>Indica si Windows muestra uno de sus comandos opcionales.</summary>
        public static bool IsShown(string name, bool fallback)
        {
            return (Read(name) ?? ReadDefault(name)) is int value ? value != 0 : fallback;
        }

        public static ModernPlacement ReadPlacement(string family)
        {
            if (string.IsNullOrEmpty(family) || !IsSupported) return ModernPlacement.Unknown;
            try
            {
                using RegistryKey key = Registry.CurrentUser.OpenSubKey(Path + "extensions\\" + family);
                return key?.GetValue("Enabled") switch
                {
                    // Mientras no se elige nada, Windows las deja en «Extensiones».
                    null or 0 => ModernPlacement.Extensions,
                    1 => ModernPlacement.MainMenu,
                    _ => ModernPlacement.Unknown
                };
            }
            catch (Exception error) when (error is SecurityException or UnauthorizedAccessException)
            {
                return ModernPlacement.Unknown;
            }
        }

        /// <summary>
        /// Cambia solo el valor de esa aplicación y comprueba que ha quedado escrito. La primera vez guarda el que tenía.
        /// </summary>
        public static void WritePlacement(string family, ModernPlacement placement)
        {
            if (placement == ModernPlacement.Unknown) return;
            if (ReadPlacement(family) == ModernPlacement.Unknown)
            {
                throw new InvalidOperationException("Windows guarda dónde sale esta entrada con un formato que ShellEd no conoce, así que no se ha cambiado.");
            }

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(Path + "extensions\\" + family))
            {
                using (RegistryKey backup = Registry.CurrentUser.CreateSubKey(BackupPath))
                {
                    // Un texto vacío indica que no tenía valor.
                    if (backup.GetValue(family) == null)
                    {
                        if (key.GetValue("Enabled") is int previous) backup.SetValue(family, previous, RegistryValueKind.DWord);
                        else backup.SetValue(family, string.Empty, RegistryValueKind.String);
                    }
                }
                key.SetValue("Enabled", placement == ModernPlacement.MainMenu ? 1 : 0, RegistryValueKind.DWord);
            }
            if (ReadPlacement(family) != placement) throw new InvalidOperationException("Windows no ha conservado el cambio de sitio de la entrada.");
        }

        private static int? Read(string name) => ReadValue(Registry.CurrentUser, name, "Enabled");

        private static int? ReadDefault(string name) => ReadValue(Registry.LocalMachine, name, "DefaultEnabled");

        private static int? ReadValue(RegistryKey root, string name, string value)
        {
            try
            {
                using RegistryKey key = root.OpenSubKey(Path + name);
                return key?.GetValue(value) as int?;
            }
            catch (Exception error) when (error is SecurityException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
