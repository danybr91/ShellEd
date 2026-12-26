using System;

namespace ShellEd
{
    /// <summary>Menú contextual, y submenú si se elige uno, al que se copia una entrada.</summary>
    internal sealed record CopyDestination(string Name, bool IsModern, MenuEditorMode Mode, bool IsDesktop = false, string Extension = null)
    {
        /// <summary>Submenú de destino, o null para el primer nivel.</summary>
        public MenuEntry Menu { get; init; }

        /// <summary>La copia sale en todos los archivos, aunque el menú que se ve sea el de una extensión.</summary>
        public bool IsForAllFiles { get; init; }

        /// <summary>Ámbito del Registro en el menú clásico.</summary>
        public string ClassicScope => IsDesktop ? RegistryMenuEntry.DesktopScope
            : Mode == MenuEditorMode.Background ? @"Directory\Background\shell"
            : Mode == MenuEditorMode.Folder ? @"Directory\shell"
            : Extension != null && !IsForAllFiles ? SpecificScope : RegistryMenuEntry.AllFilesScope;

        /// <summary>Ámbito que se lee aparte de los generales, o null.</summary>
        public string SpecificScope => IsDesktop ? RegistryMenuEntry.DesktopScope
            : Extension != null ? RegistryMenuEntry.ExtensionScopePrefix + Extension + @"\shell" : null;

        public bool IsSameMenu(CopyDestination other) => IsModern == other.IsModern && Mode == other.Mode && IsDesktop == other.IsDesktop
            && string.Equals(Extension, other.Extension, StringComparison.OrdinalIgnoreCase);
    }
}
