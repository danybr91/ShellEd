using System.Collections.ObjectModel;

namespace ShellEd
{
    /// <summary>Describe dónde aparece una entrada en una colección del menú.</summary>
    internal sealed class EntryPlacement
    {
        public ObservableCollection<MenuEntry> Collection { get; set; }
        public MenuEntry Entry { get; set; }
        public int Index { get; set; }
    }
}
