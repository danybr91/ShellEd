using System.Collections.Generic;

namespace ShellEd
{
    /// <summary>Guarda las ubicaciones de una entrada mientras cambia entre menús.</summary>
    internal sealed class EntryPlacementSnapshot
    {
        public bool IsExtended { get; set; }
        public List<EntryPlacement> Placements { get; set; } = new List<EntryPlacement>();
    }
}
