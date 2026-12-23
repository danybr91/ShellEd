using System;
using System.Collections.Generic;
using System.Linq;

namespace ShellEd
{
    /// <summary>
    /// Compone el menú moderno completo: los comandos de Windows, las entradas del menú principal y las de «Extensiones de
    /// aplicaciones». Los de Windows son una muestra, porque no se pueden consultar.
    /// </summary>
    internal sealed class ModernPreviewComposer
    {
        internal const string ExtensionsTitle = "Extensiones de aplicaciones";
        internal const string HiddenTitle = "No salen en el menú";
        private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".bmp", ".gif", ".heic", ".jfif", ".jpe", ".jpeg", ".jpg", ".png", ".tif", ".tiff"
        };

        /// <summary>Se reutilizan para que la vista previa no cambie si el menú es el mismo.</summary>
        private readonly Dictionary<string, ModernSampleEntry> samples = new();

        public List<MenuEntry> Compose(IEnumerable<ModernMenuEntry> extensions, IEnumerable<MenuEntry> own,
            MenuEditorMode mode, bool desktop, string fileExtension)
        {
            List<MenuEntry> entries = Merge(extensions, own);
            var menu = new List<MenuEntry>();
            menu.AddRange(mode == MenuEditorMode.Background ? GetBackgroundCommands(desktop)
                : mode == MenuEditorMode.Folder ? GetFolderCommands() : GetFileCommands(fileExtension));
            menu.Add(Separator(1));

            menu.AddRange(entries.Where(entry => !IsInExtensions(entry)));
            var others = entries.Where(IsInExtensions).ToList();
            bool showsExtensions = ModernMenuPreferences.ShowsExtensions;
            if (others.Count > 0 && showsExtensions) AddGroup(menu, ExtensionsTitle, "\uE71D", others);
            menu.Add(Separator(2));

            if (ModernMenuPreferences.IsShown("ShowCustomizeMenu", false)) menu.Add(Sample("Personalizar menú", "\uE713"));
            if (ModernMenuPreferences.IsShown("ShowMore", true)) menu.Add(Sample("Mostrar más opciones", "\uE712"));
            if (others.Count > 0 && !showsExtensions)
            {
                // No están en el menú, pero hay que poder elegirlas para cambiarlas.
                menu.Add(Separator(3));
                AddGroup(menu, HiddenTitle, null, others);
            }

            foreach (MenuEntry entry in entries) entry.IsIndented = !showsExtensions && others.Contains(entry);
            return menu;
        }

        internal static bool IsInExtensions(MenuEntry entry)
        {
            return entry is IModernPlacement item && (item.Placement == ModernPlacement.Extensions
                || (item.Placement == ModernPlacement.Unknown && ModernMenuPreferences.IsSupported));
        }

        /// <summary>Junta las extensiones de otros programas con las entradas propias, donde Windows suele colocarlas.</summary>
        private static List<MenuEntry> Merge(IEnumerable<ModernMenuEntry> extensions, IEnumerable<MenuEntry> own)
        {
            var entries = extensions.Cast<MenuEntry>().ToList();
            int index = entries.FindIndex(entry => entry is ModernMenuEntry extension && (extension.ItemType.StartsWith('.')
                || string.Compare(extension.Package, ModernPackageBuilder.GetPackageName(1), StringComparison.OrdinalIgnoreCase) > 0));
            entries.InsertRange(index < 0 ? entries.Count : index, own);
            return entries;
        }

        private void AddGroup(List<MenuEntry> menu, string title, string glyph, IList<MenuEntry> entries)
        {
            if (!samples.TryGetValue(title, out ModernSampleEntry heading))
            {
                samples[title] = heading = new ModernSampleEntry(title, glyph, glyph != null) { IsHeading = true };
            }
            menu.Add(heading);
            if (!heading.IsMenu)
            {
                menu.AddRange(entries);
            }
            else if (!entries.SequenceEqual(heading.Children))
            {
                heading.Children.Clear();
                foreach (MenuEntry entry in entries) heading.Children.Add(entry);
            }
        }

        private IEnumerable<MenuEntry> GetFileCommands(string extension)
        {
            yield return IconRow("archivo", ("Cortar", "\uE8C6"), ("Copiar", "\uE8C8"), ("Cambiar nombre", "\uE8AC"),
                ("Compartir", "\uE72D"), ("Eliminar", "\uE74D"));
            yield return Sample("Abrir con", "\uE7AC", true);
            if (ModernMenuPreferences.IsShown(@"verbs\print", false)) yield return Sample("Imprimir", "\uE749");
            if (extension != null && ImageExtensions.Contains(extension) && ModernMenuPreferences.IsShown(@"verbs\rotate90", false))
            {
                yield return Sample("Girar a la derecha", "\uE7AD");
                yield return Sample("Girar a la izquierda", "\uE7A7");
            }
            foreach (MenuEntry entry in GetItemCommands()) yield return entry;
        }

        private IEnumerable<MenuEntry> GetFolderCommands()
        {
            yield return IconRow("carpeta", ("Cortar", "\uE8C6"), ("Copiar", "\uE8C8"), ("Cambiar nombre", "\uE8AC"), ("Eliminar", "\uE74D"));
            yield return Sample("Abrir", "\uE838");
            yield return Sample("Abrir en una pestaña nueva", "\uE8B4");
            yield return Sample("Abrir en ventana nueva", "\uE8A7");
            foreach (MenuEntry entry in GetItemCommands()) yield return entry;
        }

        private IEnumerable<MenuEntry> GetItemCommands()
        {
            if (ModernMenuPreferences.IsShown(@"verbs\sendto", false)) yield return Sample("Enviar a", "\uE724", true);
            if (ModernMenuPreferences.IsShown(@"verbs\link", false)) yield return Sample("Crear acceso directo", "\uE71B");
            if (ModernMenuPreferences.IsShown(@"verbs\copyaspath", true)) yield return Sample("Copiar como ruta de acceso", "\uE8C8");
            yield return Sample("Comprimir en", "\uF012", true);
            yield return Sample("Agregar a Favoritos", "\uE734");
            yield return Sample("Propiedades", "\uE90F");
        }

        private IEnumerable<MenuEntry> GetBackgroundCommands(bool desktop)
        {
            yield return Sample("Ver", "\uE8A9", true);
            yield return Sample("Ordenar por", "\uE8CB", true);
            if (!desktop) yield return Sample("Agrupar por", "\uF168", true);
            yield return Sample("Actualizar", "\uE72C");
            yield return Sample("Nuevo", "\uE710", true);
            if (desktop)
            {
                yield return Sample("Configuración de pantalla", "\uE7F4");
                yield return Sample("Personalizar", "\uE771");
            }
            else
            {
                yield return Sample("Propiedades", "\uE90F");
            }
        }

        private ModernSampleEntry Sample(string name, string glyph, bool isMenu = false)
        {
            if (!samples.TryGetValue(name, out ModernSampleEntry sample)) samples[name] = sample = new ModernSampleEntry(name, glyph, isMenu);
            return sample;
        }

        private ModernSampleEntry IconRow(string key, params (string Name, string Glyph)[] buttons)
        {
            if (!samples.TryGetValue(key, out ModernSampleEntry row))
            {
                samples[key] = row = new ModernSampleEntry(null) { Buttons = buttons.Select(button => new ModernSampleEntry(button.Name, button.Glyph)).ToList() };
            }
            return row;
        }

        private ModernSampleEntry Separator(int number)
        {
            string key = "separador " + number;
            if (!samples.TryGetValue(key, out ModernSampleEntry separator)) samples[key] = separator = new ModernSampleEntry(null) { IsSeparator = true };
            return separator;
        }
    }
}
