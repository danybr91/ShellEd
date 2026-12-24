using System;
using System.Collections.Generic;
using System.Linq;

namespace ShellEd
{
    /// <summary>Relaciona los menús del editor con los sitios donde aparece una entrada moderna.</summary>
    internal static class ModernMenuScope
    {
        /// <summary>Limita una entrada nueva al menú en el que se crea.</summary>
        public static void Assign(ModernMenuNode node, MenuEditorMode mode, bool desktop, string extension)
        {
            node.Extensions = null;
            if (mode == MenuEditorMode.Background)
            {
                // Como en el menú clásico, el fondo de las carpetas incluye el Escritorio.
                node.Places = desktop ? new List<string> { ModernMenuPlaces.Desktop }
                    : new List<string> { ModernMenuPlaces.Background, ModernMenuPlaces.Desktop };
            }
            else if (mode == MenuEditorMode.Folder)
            {
                node.Places = new List<string> { ModernMenuPlaces.Folder };
            }
            else
            {
                node.Places = new List<string> { ModernMenuPlaces.File };
                if (extension != null) node.Extensions = new List<string> { extension };
            }
        }

        public static bool Matches(ModernMenuNode node, MenuEditorMode mode, bool desktop, string extension)
        {
            string place = mode == MenuEditorMode.File ? ModernMenuPlaces.File
                : mode == MenuEditorMode.Folder ? ModernMenuPlaces.Folder
                : desktop ? ModernMenuPlaces.Desktop : ModernMenuPlaces.Background;
            if (node.Places != null && !node.Places.Contains(place)) return false;
            return mode != MenuEditorMode.File || node.Extensions == null
                || node.Extensions.Contains(extension ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Uno de los menús en los que sale una entrada.</summary>
        public static CopyDestination GetDestination(ModernMenuNode node)
        {
            bool Has(string place) => node.Places == null || node.Places.Contains(place);
            return Has(ModernMenuPlaces.File) ? new CopyDestination(null, true, MenuEditorMode.File, false, node.Extensions?.FirstOrDefault())
                : Has(ModernMenuPlaces.Folder) ? new CopyDestination(null, true, MenuEditorMode.Folder)
                : new CopyDestination(null, true, MenuEditorMode.Background, !Has(ModernMenuPlaces.Background));
        }

        public static string Describe(ModernMenuNode node)
        {
            bool Has(string place) => node.Places == null || node.Places.Contains(place);
            var parts = new List<string>();
            if (Has(ModernMenuPlaces.File)) parts.Add(node.Extensions == null ? "Todos los archivos" : "Archivos " + string.Join(", ", node.Extensions));
            if (Has(ModernMenuPlaces.Folder)) parts.Add("Carpetas");
            if (Has(ModernMenuPlaces.Background)) parts.Add(Has(ModernMenuPlaces.Desktop) ? "Fondo de las carpetas y del Escritorio" : "Fondo de las carpetas");
            else if (Has(ModernMenuPlaces.Desktop)) parts.Add("Solo el Escritorio");
            return string.Join(", ", parts);
        }
    }
}
