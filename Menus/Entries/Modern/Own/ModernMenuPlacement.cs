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

    /// <summary>
    /// Lee si una entrada sale en el menú principal o dentro de «Extensiones de aplicaciones», según lo elegido en la
    /// Configuración de Windows. Microsoft no documenta dónde lo guarda, así que solo se lee, y ante la duda no se dice nada.
    /// </summary>
    internal static class ModernMenuPlacement
    {
        private const string Preferences = @"Software\Microsoft\Windows\CurrentVersion\Explorer\ContextMenu\Preferences\";

        public static ModernPlacement Read(int slot)
        {
            if (slot <= 0) return ModernPlacement.Unknown;
            try
            {
                return ReadEnabled("extensions\\" + ModernPackageBuilder.GetFamilyName(slot)) switch
                {
                    1 => ModernPlacement.MainMenu,
                    0 when ReadEnabled("ShowExtensions") is null or 1 => ModernPlacement.Extensions,
                    _ => ModernPlacement.Unknown
                };
            }
            catch (Exception error) when (error is SecurityException or UnauthorizedAccessException)
            {
                return ModernPlacement.Unknown;
            }
        }

        private static int? ReadEnabled(string name)
        {
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(Preferences + name);
            return key?.GetValue("Enabled") as int?;
        }
    }
}
