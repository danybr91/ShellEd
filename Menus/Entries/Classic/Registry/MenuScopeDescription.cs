using System;

namespace ShellEd
{
    /// <summary>Describe a qué elementos se aplica un ámbito del Registro.</summary>
    internal static class MenuScopeDescription
    {
        public static string Describe(string path)
        {
            if (Matches(path, @"*\shell")) return "Todos los archivos";
            if (Matches(path, @"AllFileSystemObjects\shell")) return "Todos los archivos y carpetas";
            if (Matches(path, @"Directory\Background\shell")) return "Fondo de las carpetas y del Escritorio";
            if (Matches(path, RegistryMenuEntry.DesktopScope)) return "Solo el Escritorio";
            if (Matches(path, @"Directory\shell") || Matches(path, @"Folder\shell")) return "Carpetas";
            if (Matches(path, RegistryMenuEntry.ExtensionScopePrefix))
            {
                string extension = path.Substring(RegistryMenuEntry.ExtensionScopePrefix.Length).Split('\\')[0];
                return "Archivos " + extension;
            }

            return path;
        }

        /// <summary>Añade el menú que contiene la entrada, si no es del primer nivel.</summary>
        public static string DescribeWithMenu(string path)
        {
            string menu = RegistryMenuEntry.GetParentName(path);
            return Describe(path) + (menu == null ? null : $" · Dentro de «{menu}»");
        }

        private static bool Matches(string path, string prefix)
        {
            return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
    }
}
