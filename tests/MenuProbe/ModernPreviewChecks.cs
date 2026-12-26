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

        /// <summary>El campo que elige entre el menú principal y «Extensiones».</summary>
        public static void RunPlacement()
        {
            using var registry = new TestRegistry();
            using var folder = new TestFolder();
            var context = new ModernServiceChecks.Context(folder.Path);
            context.Service.InstallCertificate(null, CancellationToken.None);
            SetPreference("ShowExtensions", 1);
            var driver = ModernEditorChecks.CreateDriver(context);
            var window = driver.Window;
            void Add(string name)
            {
                driver.Call("AddCommand_Click", null, null);
                window.SelectedEntry.Name = name;
                window.SelectedEntry.Executable = "notepad.exe";
            }
            void Save()
            {
                driver.Show();
                driver.Call("SaveChanges");
            }
            ModernPlacement Read(int slot) => ModernMenuPreferences.ReadPlacement(ModernPackageBuilder.GetFamilyName(slot));

            Add("Primera");
            Check("Una entrada nueva empieza en «Extensiones»", window.IsPlacedInExtensions && window.CanChangePlacement && window.PlacementNote == null);
            driver.Call("SetPlacement", ModernPlacement.MainMenu);
            Check("Se cambia en la simulación, sin tocar Windows", window.IsPlacedInMainMenu && window.CanUndo && Value(ModernPackageBuilder.GetFamilyName(1)) == null);
            Save();
            Check("Al guardar se escribe en Windows", Value(ModernPackageBuilder.GetFamilyName(1)) is 1 && window.PendingCount == 0);
            Add("Segunda");
            Save();
            Check("La que se queda en «Extensiones» no escribe nada", Value(ModernPackageBuilder.GetFamilyName(2)) == null);

            driver.Selected = driver.Find("Primera");
            driver.Call("SetPlacement", ModernPlacement.Extensions);
            driver.Call("UndoLastChange");
            Check("Se puede deshacer", window.IsPlacedInMainMenu && window.PendingCount == 0);
            driver.Selected = driver.Find("Segunda");
            driver.Call("SetPlacement", ModernPlacement.MainMenu);
            driver.Call("SetPlacement", ModernPlacement.Extensions);
            driver.Call("DiscardPendingChanges");
            Check("Descartar la deja como estaba", window.IsPlacedInExtensions);

            var entries = driver.Get<System.Collections.ObjectModel.ObservableCollection<MenuEntry>>("modernEntries");
            entries.Move(0, 1);
            Save();
            Check("Al ordenar, cada entrada conserva su sitio", context.Titles() == "1:Segunda,2:Primera"
                && Read(1) == ModernPlacement.Extensions && Read(2) == ModernPlacement.MainMenu);
            using (var backup = Registry.CurrentUser.OpenSubKey(@"Software\ShellEd\ModernPlacement"))
            {
                Check("Conserva el valor que había antes del primer cambio", backup.GetValue(ModernPackageBuilder.GetFamilyName(1)) is "");
            }

            SetPreference(@"extensions\" + ModernPackageBuilder.GetFamilyName(1), 1);
            foreach (OwnModernMenuEntry entry in entries) entry.UpdatePlacement();
            driver.Selected = driver.Find("Segunda");
            Check("Un cambio hecho en la Configuración se ve en ShellEd", window.IsPlacedInMainMenu);

            SetPreference(@"extensions\" + Family, 0);
            SetPreference(@"extensions\Vecina_1", 0);
            var other = new ModernMenuEntry("Otra", "Abrir con Otra", "*", "{1}", Family);
            driver.Selected = other;
            Check("La entrada de otra aplicación solo permite elegir el sitio", window.ShowsPlacement && window.CanChangePlacement && !window.CanEditSelection
                && window.PlacementNote.StartsWith("Se aplica a todas"));
            driver.Call("SetPlacement", ModernPlacement.MainMenu);
            Check("Tampoco escribe hasta guardar", window.IsPlacedInMainMenu && Value(Family) is 0);
            driver.Call("SaveChanges");
            Check("Al guardar cambia solo esa aplicación", Value(Family) is 1 && Value("Vecina_1") is 0 && window.PendingCount == 0);
            using (var backup = Registry.CurrentUser.OpenSubKey(@"Software\ShellEd\ModernPlacement"))
            {
                Check("Y guarda copia del valor anterior", backup.GetValue(Family) is 0 && backup.GetValue("Vecina_1") == null);
            }

            driver.Selected = null;
            driver.Selected = other;
            SetPreference("ShowExtensions", 0);
            driver.Call("SetPlacement", ModernPlacement.Extensions);
            Check("Avisa si ahí no va a salir", window.PlacementNote.Contains("no sale en el menú") && window.ModernPreviewNote.Contains("desactivado"));
            driver.Call("DiscardPendingChanges");
            driver.Selected = null;
            Add("Tercera");
            Check("Con el submenú desactivado, una nueva empieza en el menú principal", window.IsPlacedInMainMenu);
            driver.Call("DiscardPendingChanges");

            using (var key = Registry.CurrentUser.CreateSubKey(Preferences + @"extensions\" + Family)) key.SetValue("Enabled", "1");
            driver.Selected = new ModernMenuEntry("Otra", "Abrir con Otra", "*", "{1}", Family);
            driver.Call("SetPlacement", ModernPlacement.Extensions);
            Check("Con un formato desconocido se desactiva y lo explica", window.ShowsPlacement && !window.CanChangePlacement && window.PendingCount == 0
                && window.PlacementNote.Contains("formato"));
            Check("Y no se escribe", ModernPackageChecks.Fails(() => ModernMenuPreferences.WritePlacement(Family, ModernPlacement.Extensions)) && Value(Family) is "1");
            driver.ClearHistory();
        }

        private static object Value(string family)
        {
            using var key = Registry.CurrentUser.OpenSubKey(Preferences + @"extensions\" + family);
            return key?.GetValue("Enabled");
        }

        internal static void SetPreference(string name, int value)
        {
            using var key = Registry.CurrentUser.CreateSubKey(Preferences + name);
            key.SetValue("Enabled", value, RegistryValueKind.DWord);
        }

        internal static string Describe(IEnumerable<MenuEntry> entries) => string.Join(",", entries.Select(entry => entry.IsSeparator ? "-"
            : entry is ModernSampleEntry { Buttons: { } buttons } ? $"[{buttons.Count}]" : (entry.IsIndented ? ">" : null) + entry.Name
            + (entry is ModernSampleEntry { IsHeading: true } ? string.Concat(entry.Children.Select(child => ",>" + child.Name)) : null)));
    }
}
