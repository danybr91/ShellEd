using System.Linq;

namespace ShellEd
{
    /// <summary>Valida los datos introducidos para una entrada del menú.</summary>
    internal static class MenuEntryValidator
    {
        /// <summary>Devuelve el motivo por el que no se puede guardar la entrada, o null. No revisa su contenido.</summary>
        public static string GetError(MenuEntry entry)
        {
            if (string.IsNullOrWhiteSpace(entry.Name)) return "Necesita un nombre visible.";
            if (entry.Kind != MenuEntryKind.Command) return null;
            if (entry.Children.Count > 0) return "Elimina los subelementos antes de cambiar un menú a entrada de comando.";
            if (string.IsNullOrWhiteSpace(entry.Executable) && entry.RegistryMetadata == null && entry.CanEdit)
            {
                return "Selecciona el programa que abre.";
            }
            return entry is OwnModernMenuEntry && CommandArguments.IsBatchFile(System.Environment.ExpandEnvironmentVariables(entry.Executable))
                ? CommandArguments.BatchFileMessage : null;
        }

        /// <summary>Indica si el menú conserva en el Registro elementos que ShellEd no puede mostrar.</summary>
        internal static bool HasReadOnlyChildren(MenuEntry entry)
        {
            return entry.RegistryMetadata?.Locations.Any(location => location.OriginalChildren?.Count > 0) == true
                || (entry.RegistryMetadata == null && (entry as RegistryMenuEntry)?.CopiedFrom?.OriginalChildren.Count > 0);
        }
    }
}
