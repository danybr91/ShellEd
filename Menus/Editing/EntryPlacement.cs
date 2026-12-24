using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ShellEd
{
    /// <summary>Describe dónde aparece una entrada en una colección del menú.</summary>
    internal sealed class EntryPlacement
    {
        public ObservableCollection<MenuEntry> Collection { get; set; }
        public MenuEntry Entry { get; set; }
        public int Index { get; set; }

        /// <summary>Entradas que tenía delante. El hueco puede ser otro si el menú ha cambiado desde entonces.</summary>
        public IList<MenuEntry> Previous { get; set; }

        /// <summary>Sitio que le corresponde ahora: detrás de la última de las que tenía delante.</summary>
        public int FindIndex() => Previous.Select(Collection.IndexOf).DefaultIfEmpty(-1).Max() + 1;
    }
}
