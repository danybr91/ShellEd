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
    /// lo guarda, así que un valor con otro formato se da por desconocido.
    /// </summary>
    internal static class ModernMenuPreferences
    {
        private const string Path = @"Software\Microsoft\Windows\CurrentVersion\Explorer\ContextMenu\Preferences\";
        private const string ExtensionsSubmenu = "ShowExtensions";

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
