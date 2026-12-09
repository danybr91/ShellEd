using System.Collections.Generic;

namespace ShellEd
{
    /// <summary>Agrupa las ubicaciones de Registro que representan una misma entrada.</summary>
    public sealed class MenuEntryRegistryMetadata
    {
        public MenuEntryRegistryMetadata()
        {
            Locations = new List<MenuEntryRegistryLocation>();
        }

        public List<MenuEntryRegistryLocation> Locations { get; private set; }

        public MenuEntryRegistryMetadata Clone()
        {
            MenuEntryRegistryMetadata clone = new MenuEntryRegistryMetadata();
            foreach (MenuEntryRegistryLocation location in Locations)
            {
                clone.Locations.Add(location.Clone());
            }

            return clone;
        }
    }
}
