using System;
using System.Globalization;

namespace ShellEd
{
    /// <summary>
    /// Huecos del menú moderno. Cada entrada del primer nivel ocupa uno, con su paquete y su clase COM, que se fijan
    /// al compilar: por eso los identificadores son iguales en todos los equipos.
    /// </summary>
    internal static class ModernMenuSlots
    {
        /// <summary>Entradas que admite el menú, y paquetes de cada reserva.</summary>
        public const int Count = 100;

        /// <summary>Clases que contiene el componente. Son más porque las primeras reservas tenían 200 paquetes.</summary>
        public const int Maximum = 200;

        public const string ClassPrefix = "5c1de7b2-9a64-4f0e-8d37-";

        public static Guid GetClassId(int slot) => new(ClassPrefix + slot.ToString("D12", CultureInfo.InvariantCulture));

        /// <summary>Devuelve el hueco de una clase COM, o 0 si no es de ShellEd.</summary>
        public static int GetSlot(Guid classId)
        {
            string id = classId.ToString("D");
            return id.StartsWith(ClassPrefix, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(id.AsSpan(ClassPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int slot)
                && slot >= 1 && slot <= Maximum ? slot : 0;
        }

        public static bool IsOwnClass(string classId) => Guid.TryParse(classId, out Guid id) && GetSlot(id) > 0;

        public static string GetDataFileName(int slot) => GetClassId(slot).ToString("D") + ".json";
    }
}
