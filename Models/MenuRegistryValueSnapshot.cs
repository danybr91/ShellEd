using Microsoft.Win32;

namespace ShellEd
{
    /// <summary>Captura el contenido y tipo original de un valor del Registro.</summary>
    public sealed class MenuRegistryValueSnapshot
    {
        public object Value { get; set; }
        public RegistryValueKind Kind { get; set; }

        public MenuRegistryValueSnapshot Clone()
        {
            object value = Value;
            if (value is byte[] bytes)
            {
                value = (byte[])bytes.Clone();
            }
            else if (value is string[] strings)
            {
                value = (string[])strings.Clone();
            }

            return new MenuRegistryValueSnapshot { Value = value, Kind = Kind };
        }
    }
}
