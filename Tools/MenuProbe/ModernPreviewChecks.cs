using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>La vista previa del menú moderno completo, según lo elegido en la Configuración de Windows.</summary>
    internal static class ModernPreviewChecks
    {
        internal const string Preferences = @"Software\Microsoft\Windows\CurrentVersion\Explorer\ContextMenu\Preferences\";
        internal const string Family = "Otra_123";

        public static void Run()
        {
            using var registry = new TestRegistry();
            foreach (string name in new[] { "ShowExtensions", "ShowMore", "ShowCustomizeMenu", @"verbs\sendto", @"verbs\link", @"verbs\copyaspath" }) SetPreference(name, 1);
            SetPreference(@"verbs\print", 0);
            SetPreference(@"verbs\rotate90", 1);
            var composer = new ModernPreviewComposer();
            ModernMenuEntry[] Others() => new[] { new ModernMenuEntry("Otra", "Abrir con Otra", "*", "{1}", Family), new ModernMenuEntry("Zeta", "Editar con Zeta", "*", "{2}", "Zeta_123") };
            var own = OwnModernMenuEntry.FromNode(new ModernMenuNode { Title = "Mía", Executable = "notepad.exe" }, 1);
            List<MenuEntry> Compose(MenuEditorMode mode = MenuEditorMode.File, bool desktop = false, string extension = ".txt")
            {
                own.UpdatePlacement();
                return composer.Compose(Others(), new[] { own }, mode, desktop, extension);
            }
            const string FileCommands = "[5],Abrir con,Enviar a,Crear acceso directo,Copiar como ruta de acceso,Comprimir en,Agregar a Favoritos,Propiedades,-,";
            const string End = "-,Personalizar menú,Mostrar más opciones";

            Check("Mientras no se elige, todo va en «Extensiones»", Describe(Compose())
                == FileCommands + "Extensiones de aplicaciones,>Abrir con Otra,>Mía,>Editar con Zeta," + End);
            SetPreference(@"extensions\ShellEd.Menu.001_t9ga3bpkcrfzr", 1);
            SetPreference(@"extensions\Zeta_123", 1);
            Check("Las del menú principal van antes del submenú", Describe(Compose())
                == FileCommands + "Mía,Editar con Zeta,Extensiones de aplicaciones,>Abrir con Otra," + End);
            SetPreference("ShowExtensions", 0);
            Check("Sin el submenú, lo que no sale queda aparte", Describe(Compose())
                == FileCommands + "Mía,Editar con Zeta," + End + ",-,No salen en el menú,>Abrir con Otra");
            SetPreference("ShowExtensions", 1);

            foreach (string name in new[] { "ShowMore", "ShowCustomizeMenu", @"verbs\sendto", @"verbs\link", @"verbs\copyaspath" }) SetPreference(name, 0);
            SetPreference(@"verbs\print", 1);
            string reduced = Describe(Compose());
            Check("No enseña los comandos de Windows desactivados", reduced.StartsWith("[5],Abrir con,Imprimir,Comprimir en,Agregar a Favoritos,Propiedades,-,Mía")
                && !reduced.Contains("Mostrar más") && !reduced.Contains("Personalizar"));
            Check("Girar solo sale en las imágenes", Describe(Compose(extension: ".png")).Contains("Girar a la derecha") && !reduced.Contains("Girar"));
            Check("El fondo y el Escritorio tienen sus comandos", Describe(Compose(MenuEditorMode.Background)).StartsWith("Ver,Ordenar por,Agrupar por,Actualizar,Nuevo,Propiedades,-,")
                && Describe(Compose(MenuEditorMode.Background, true)).StartsWith("Ver,Ordenar por,Actualizar,Nuevo,Configuración de pantalla,Personalizar,-,"));
            Check("Las carpetas también", Describe(Compose(MenuEditorMode.Folder)).StartsWith("[4],Abrir,"));
            Check("Lo de Windows no se puede elegir ni editar", Compose().Where(entry => entry is ModernSampleEntry)
                .All(entry => !entry.CanEdit && !entry.IsSelectable && !entry.CanReorder && !entry.CanShowHide));

            using (var key = Registry.CurrentUser.CreateSubKey(Preferences + @"extensions\" + Family)) key.SetValue("Enabled", "sí");
            Check("Un valor con otro formato se da por desconocido", ModernMenuPreferences.ReadPlacement(Family) == ModernPlacement.Unknown
                && ModernMenuPreferences.ReadPlacement("Zeta_123") == ModernPlacement.MainMenu && ModernMenuPreferences.ReadPlacement("Nueva_1") == ModernPlacement.Extensions);
        }

        internal static void SetPreference(string name, int value)
        {
            using var key = Registry.CurrentUser.CreateSubKey(Preferences + name);
            key.SetValue("Enabled", value, RegistryValueKind.DWord);
        }

        internal static string Describe(IEnumerable<MenuEntry> entries) => string.Join(",", entries.Select(entry => entry.IsSeparator ? "-"
            : entry is ModernSampleEntry { Buttons: { } buttons } ? $"[{buttons.Count}]" : (entry.IsIndented ? ">" : null) + entry.Name));
    }
}
