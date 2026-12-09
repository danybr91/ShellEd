using System.Collections.Generic;

namespace ShellEd
{
    /// <summary>Captura los valores y subclaves originales de una clave del Registro.</summary>
    public sealed class MenuRegistryKeySnapshot
    {
        public MenuRegistryKeySnapshot()
        {
            Values = new Dictionary<string, MenuRegistryValueSnapshot>(System.StringComparer.OrdinalIgnoreCase);
            SubKeys = new Dictionary<string, MenuRegistryKeySnapshot>(System.StringComparer.OrdinalIgnoreCase);
        }

        public Dictionary<string, MenuRegistryValueSnapshot> Values { get; private set; }
        public Dictionary<string, MenuRegistryKeySnapshot> SubKeys { get; private set; }

        public MenuRegistryKeySnapshot Clone()
        {
            MenuRegistryKeySnapshot clone = new MenuRegistryKeySnapshot();
            foreach (KeyValuePair<string, MenuRegistryValueSnapshot> value in Values)
            {
                clone.Values.Add(value.Key, value.Value.Clone());
            }

            foreach (KeyValuePair<string, MenuRegistryKeySnapshot> subKey in SubKeys)
            {
                clone.SubKeys.Add(subKey.Key, subKey.Value.Clone());
            }

            return clone;
        }
    }
}
