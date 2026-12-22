using System.Collections.Generic;
using System.Linq;

namespace ShellEd
{
    /// <summary>Valida los datos introducidos para una entrada del menú.</summary>
    internal static class MenuEntryValidator
    {
        public static bool TryValidate(IEnumerable<IEnumerable<MenuEntry>> entryGroups, out string error)
        {
            foreach (IEnumerable<MenuEntry> entries in entryGroups)
            {
                if (!TryValidateEntries(entries, out error))
                {
                    return false;
                }
            }

            error = string.Empty;
            return true;
        }

        private static bool TryValidateEntries(IEnumerable<MenuEntry> entries, out string error)
        {
            foreach (MenuEntry entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.Name))
                {
                    error = "Cada elemento necesita un nombre visible.";
                    return false;
                }

                if (entry.Kind == MenuEntryKind.Menu && entry.Children.Count == 0
                    && !HasReadOnlyChildren(entry))
                {
                    error = "Añade al menos una entrada dentro de cada menú.";
                    return false;
                }

                if (entry.Kind == MenuEntryKind.Command && entry.Children.Count > 0)
                {
                    error = "Elimina los subelementos antes de cambiar un menú a entrada de comando.";
                    return false;
                }

                if (entry.Kind == MenuEntryKind.Command
                    && string.IsNullOrWhiteSpace(entry.Executable)
                    && entry.RegistryMetadata == null && entry.CanEdit)
                {
                    error = "Selecciona el programa de cada entrada de comando.";
                    return false;
                }

                if (entry is OwnModernMenuEntry { IsMenu: false } && CommandArguments.IsBatchFile(System.Environment.ExpandEnvironmentVariables(entry.Executable)))
                {
                    error = "«" + entry.Name + "»: " + CommandArguments.BatchFileMessage;
                    return false;
                }

                if (!TryValidateEntries(entry.Children, out error))
                {
                    return false;
                }
            }

            error = string.Empty;
            return true;
        }

        /// <summary>Indica si el menú conserva en el Registro elementos que ShellEd no puede mostrar.</summary>
        private static bool HasReadOnlyChildren(MenuEntry entry)
        {
            return entry.RegistryMetadata?.Locations.Any(location => location.OriginalChildren?.Count > 0) == true
                || (entry.RegistryMetadata == null && (entry as RegistryMenuEntry)?.CopiedFrom?.OriginalChildren.Count > 0);
        }
    }
}
