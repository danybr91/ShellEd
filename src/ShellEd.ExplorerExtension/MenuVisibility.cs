using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ShellEd.ExplorerExtension
{
    /// <summary>Decide si una entrada del primer nivel aparece en el menú que se está abriendo.</summary>
    internal static class MenuVisibility
    {
        /// <summary>Máximo de elementos seleccionados, el mismo que aplica Windows a los comandos del menú clásico.</summary>
        public const int MaximumSelection = 15;

        private const string Unknown = "unknown";
        private const string Mixed = "mixed";

        public static bool IsVisible(ModernMenuNode node, IntPtr items, MenuSite site)
        {
            // Un menú recién creado puede guardarse antes que sus comandos: hasta entonces no hay nada que abrir.
            if (node.Children?.Count == 0) return false;
            if (site?.IsClassic == true || IsClassicForced()) return false;
            uint count = ShellSelection.Count(items);
            if (count > MaximumSelection) return false;

            var selection = ShellSelection.Read(items, MaximumSelection);
            // Un elemento sin ruta, como «Este equipo», no se puede pasar a un programa.
            if (selection.Count < count) return false;
            return Matches(node, FindPlace(selection, site), selection.Where(item => !item.IsFolder).Select(item => item.Path));
        }

        internal static string FindPlace(IReadOnlyList<(string Path, bool IsFolder)> selection, MenuSite site)
        {
            string background = site == null ? Unknown : site.IsDesktop ? ModernMenuPlaces.Desktop : ModernMenuPlaces.Background;
            if (selection.Count == 0) return background;
            // En el fondo, Windows puede indicar la propia carpeta abierta como elemento seleccionado.
            if (selection.Count == 1 && selection[0].IsFolder && site?.Folder != null && IsSamePath(selection[0].Path, site.Folder)) return background;

            int folders = selection.Count(item => item.IsFolder);
            return folders == 0 ? ModernMenuPlaces.File : folders == selection.Count ? ModernMenuPlaces.Folder : Mixed;
        }

        internal static bool Matches(ModernMenuNode node, string place, IEnumerable<string> files)
        {
            // Si Windows no da datos, es mejor mostrarla que perderla.
            if (place == Unknown || node.Places == null) return true;
            if (place == Mixed
                ? !node.Places.Contains(ModernMenuPlaces.File) || !node.Places.Contains(ModernMenuPlaces.Folder)
                : !node.Places.Contains(place)) return false;
            return node.Extensions == null
                || files.All(file => node.Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase));
        }

        /// <summary>Indica si el usuario tiene anulado el menú moderno: entonces cualquier menú que se abra es el clásico.</summary>
        internal static bool IsClassicForced()
        {
            foreach (string component in new[] { "{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}", "{51668040-5e31-4023-bbe3-149163bd80f1}" })
            {
                using RegistryKey server = Registry.CurrentUser.OpenSubKey(@"Software\Classes\CLSID\" + component + @"\InprocServer32");
                if (server?.GetValue("") is string { Length: 0 }) return true;
            }
            return false;
        }

        private static bool IsSamePath(string first, string second)
        {
            return string.Equals(first.TrimEnd('\\'), second.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
    }
}
