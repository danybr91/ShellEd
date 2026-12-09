using System.Collections.Generic;

namespace ShellEd
{
    /// <summary>Guarda las subclaves originales de una entrada del Registro.</summary>
    internal sealed class OriginalChildrenSnapshot
    {
        public MenuEntryRegistryLocation Location { get; set; }
        public List<string> Children { get; set; }
    }
}
