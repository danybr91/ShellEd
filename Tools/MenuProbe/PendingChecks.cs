using Microsoft.Win32;
using System;
using System.Linq;
using System.Threading;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Guardado e historial por menú: elementos pendientes, guardar uno o todos y errores.</summary>
    internal static class PendingChecks
    {
        private const string Files = @"Software\Classes\*\shell\";

        public static void RunClassic()
        {
            using var registry = new TestRegistry();
            foreach (string name in new[] { "Primera", "Segunda", "Tercera", @"Menu\shell\uno", @"Menu\shell\dos", @"Menu\shell\tres" }) AddCommand(name);
            SetValue("Menu", "MUIVerb", "Menu");
            using (var folder = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Directory\shell\Carpeta\command")) folder.SetValue("", "notepad.exe \"%1\"");
            var driver = new WindowDriver();
            var window = driver.Window;
            string message = null;
            driver.Set("showSaveErrors", (Action<string>)(text => message = text));
            driver.Set("isModernMenu", false);
            driver.Call("SetMode", MenuEditorMode.File);
            driver.Show();
            Check("Al empezar no hay nada pendiente", window.PendingCount == 0 && window.SaveAllText == "Guardar todos" && !window.CanSaveSelection);

            Rename(driver, "Primera", "Primera B");
            Rename(driver, "Segunda", "Segunda B");
            driver.Open("Menu");
            Rename(driver, "uno", "uno B");
            Check("Se cambia de elemento y de submenú sin preguntar", window.PendingCount == 3 && window.SaveAllText == "Guardar todos (3)");
            driver.Call("CloseSubmenu");
            driver.Show();
            Check("Cada elemento pendiente queda marcado, y el menú que lo contiene", Pending(driver) == "Menu,Primera B,Segunda B"
                && driver.Find("Primera B").PendingNote == "Tiene cambios sin guardar");

            driver.Selected = driver.Find("Primera B");
            driver.Call("SaveSelectedEntry");
            Check("«Guardar elemento» solo guarda el elegido", ReadName("Primera") == "Primera B" && ReadName("Segunda") == "Segunda"
                && ReadName(@"Menu\shell\uno") == "uno" && Pending(driver) == "Menu,Segunda B");
            driver.Selected = driver.Find("Primera B");
            driver.Call("UndoLastChange");
            Check("Deshacer abre el submenú del cambio y elige su elemento", window.SelectedEntry?.Name == "uno" && driver.Names().Contains("dos"));
            driver.Call("UndoLastChange");
            Check("Y sigue con el del primer nivel, sin tocar lo guardado", window.SelectedEntry?.Name == "Segunda" && window.PendingCount == 0
                && !window.CanUndo && driver.Entries.Any(entry => entry.Name == "Primera B"));
            driver.Call("RedoLastChange");
            driver.Call("RedoLastChange");
            Check("Rehacer recorre el mismo camino", window.SelectedEntry?.Name == "uno B" && window.PendingCount == 2);

            driver.Show();
            driver.Selected = driver.Find("tres");
            driver.Call("MoveSelected", -1);
            driver.Selected = driver.Find("uno B");
            driver.Call("SaveSelectedEntry");
            Check("Un elemento de un submenú se guarda sin su orden", ReadName(@"Menu\shell\uno") == "uno B" && !driver.Find("uno B").IsPending
                && driver.Get<System.Collections.Generic.IReadOnlyCollection<MenuEntry>>("reorderedMenus").Count == 1);
            driver.Call("CloseSubmenu");
            driver.Show();
            string order = string.Join(",", driver.Find("Menu").Children.Select(entry => entry.Name));
            driver.Selected = driver.Find("Menu");
            driver.Call("SaveSelectedEntry");
            driver.Show();
            Check("Guardar un menú guarda su contenido y su orden", !driver.Find("Menu").IsPending
                && string.Join(",", RegistryMenuEntry.Load(MenuEditorMode.File).Single(entry => entry.Name == "Menu").Children.Select(entry => entry.Name)) == order
                && Pending(driver) == "Segunda B");
            driver.Call("ReloadEntriesFromRegistry");
            driver.ClearHistory();
            driver.Show();

            // Una entrada sin programa y otra que ya no existe: el resto se guarda.
            Rename(driver, "Segunda", "Segunda C");
            Rename(driver, "Tercera", "Tercera C");
            Registry.CurrentUser.DeleteSubKeyTree(Files + "Tercera");
            driver.Call("AddCommand_Click", null, null);
            window.SelectedEntry.Name = "Sin programa";
            Check("«Guardar todos» avisa si algo falla", !(bool)driver.Call("SaveChanges") && message.Contains("Tercera C") && message.Contains("Sin programa") && !message.Contains("Segunda"));
            driver.Show();
            Check("Lo demás se guarda y lo que falla sigue pendiente con su error", ReadName("Segunda") == "Segunda C" && window.PendingCount == 2
                && Pending(driver) == "Sin programa,Tercera C" && driver.Find("Sin programa").PendingNote.StartsWith("No se pudo guardar: "));
            Check("Y se elige lo que hay que corregir", window.SelectedEntry.SaveError != null);
            driver.Selected = driver.Find("Sin programa");
            window.SelectedEntry.Executable = "notepad.exe";
            Check("Al corregirlo se borra el error y se puede guardar", window.SelectedEntry.SaveError == null && (bool)driver.Call("SaveSelectedEntry") && window.PendingCount == 1);
            driver.Call("DiscardPendingChanges");
            Check("Descartar lo pendiente no toca lo guardado", window.PendingCount == 0 && ReadName("Segunda") == "Segunda C");

            // Un menú nuevo con contenido.
            driver.Call("ReloadEntriesFromRegistry");
            driver.Show();
            driver.Call("AddMenu_Click", null, null);
            window.SelectedEntry.Name = "Nuevo";
            driver.Open("Nuevo");
            driver.Call("AddCommand_Click", null, null);
            window.SelectedEntry.Name = "Dentro";
            window.SelectedEntry.Executable = "notepad.exe";
            driver.Show();
            Check("Guardar un elemento de un menú nuevo guarda también el menú", (bool)driver.Call("SaveSelectedEntry") && window.PendingCount == 0
                && RegistryMenuEntry.Load(MenuEditorMode.File).Single(entry => entry.Name == "Nuevo").Children.Single().Name == "Dentro");

            driver.Call("CloseSubmenu");
            driver.Show();
            driver.Selected = driver.Find("Primera B");
            driver.Call("MoveSelected", 1);
            driver.Call("MoveSelected", 1);
            string moved = driver.Names();
            Rename(driver, "Segunda C", "Segunda D");
            driver.Call("SaveSelectedEntry");
            Check("El orden cambiado sigue pendiente al guardar un elemento", window.PendingCount == 1 && window.CanUndo && ReadName("Segunda") == "Segunda D");
            Check("Y se guarda con «Guardar todos»", (bool)driver.Call("SaveChanges") && window.PendingCount == 0 && !window.CanUndo
                && driver.Names() == moved.Replace("Segunda C", "Segunda D"));
            driver.ClearHistory();
        }

        public static void RunModern()
        {
            using var registry = new TestRegistry();
            using var folder = new TestFolder();
            var context = new ModernServiceChecks.Context(folder.Path);
            context.Service.InstallCertificate(null, CancellationToken.None);
            var driver = ModernEditorChecks.CreateDriver(context);
            var window = driver.Window;
            string message = null;
            driver.Set("showSaveErrors", (Action<string>)(text => message = text));
            void Add(string name, string program = "notepad.exe")
            {
                driver.Call("AddCommand_Click", null, null);
                window.SelectedEntry.Name = name;
                window.SelectedEntry.Executable = program;
                driver.Show();
            }
            string Titles() => context.Titles();
            string Children(int index) => string.Join(",", context.Storage.Load(out _)[index].Node.Children.Select(child => child.Title));

            Add("A");
            Add("B");
            Add("C");
            Check("Las nuevas se acumulan sin preguntar", window.PendingCount == 3 && Titles() == "");
            driver.Selected = driver.Find("B");
            Check("«Guardar elemento» guarda solo una nueva", (bool)driver.Call("SaveSelectedEntry") && Titles() == "1:B" && window.PendingCount == 2);
            Check("«Guardar todos» respeta el orden de la vista", (bool)driver.Call("SaveChanges") && Titles() == "1:A,2:B,3:C" && window.PendingCount == 0 && !window.CanUndo);

            foreach (string name in new[] { "B", "C" })
            {
                driver.Selected = driver.Find(name);
                driver.Call("SetPlacement", ModernPlacement.MainMenu);
                driver.Call("SaveSelectedEntry");
            }
            Rename(driver, "A", "A2");
            driver.Show();
            driver.Selected = driver.Find("C");
            driver.Call("MoveSelected", -1);
            Rename(driver, "B", "B2");
            driver.Call("SaveSelectedEntry");
            Check("Un elemento se guarda sin el orden ni los cambios de otros", Titles() == "1:A,2:B2,3:C" && window.PendingCount == 2);
            driver.Call("UndoLastChange");
            Check("Lo ya guardado sale del historial", driver.Names() == "A2,B2,C" && window.PendingCount == 1);
            driver.Call("RedoLastChange");
            Check("Al guardar todo se aplica el orden", (bool)driver.Call("SaveChanges") && Titles() == "1:A2,2:C,3:B2"
                && ModernMenuPreferences.ReadPlacement(ModernPackageBuilder.GetFamilyName(2)) == ModernPlacement.MainMenu
                && ModernMenuPreferences.ReadPlacement(ModernPackageBuilder.GetFamilyName(1)) != ModernPlacement.MainMenu);

            driver.Call("AddMenu_Click", null, null);
            window.SelectedEntry.Name = "Menú";
            driver.Open("Menú");
            Add("uno");
            Add("dos");
            Add("tres");
            driver.Selected = driver.Find("dos");
            Check("Guardar un elemento de un menú nuevo guarda también el menú", (bool)driver.Call("SaveSelectedEntry") && Children(3) == "dos" && window.PendingCount == 2);
            driver.Selected = driver.Find("uno");
            driver.Call("Remove_Click", null, null);
            Check("Quitar uno pendiente no guarda nada", Children(3) == "dos" && window.PendingCount == 1);
            driver.Call("CloseSubmenu");
            driver.Show();
            driver.Selected = driver.Find("Menú");
            Check("Guardar el menú guarda su contenido", (bool)driver.Call("SaveSelectedEntry") && Children(3) == "dos,tres" && window.PendingCount == 0);

            Rename(driver, "A2", "A3");
            Add("Lote", "script.bat");
            Rename(driver, "C", "C3");
            context.Registrar.FailOn = 2;
            Check("Si falla un elemento, los demás se guardan", !(bool)driver.Call("SaveChanges") && message.Contains("Lote"));
            context.Registrar.FailOn = 0;
            Check("El que falla sigue pendiente", Titles().StartsWith("1:A3,") && driver.Find("Lote").SaveError != null && !Titles().Contains("Lote"));
            driver.Selected = driver.Find("Lote");
            window.SelectedEntry.Executable = "notepad.exe";
            Check("Corregido, se guarda", (bool)driver.Call("SaveChanges") && Titles().Contains("Lote") && Titles().Contains("C3") && window.PendingCount == 0);

            Rename(driver, "A3", "A4");
            driver.Call("Remove_Click", null, null);
            Check("Quitar uno con cambios no deja nada pendiente", window.PendingCount == 0 && !Titles().Contains("A3"));
            driver.ClearHistory();
        }

        private static void Rename(WindowDriver driver, string name, string value)
        {
            driver.Selected = driver.Find(name);
            driver.Window.SelectedEntry.Name = value;
        }

        private static string Pending(WindowDriver driver) =>
            string.Join(",", driver.Entries.Where(entry => entry.IsPending).Select(entry => entry.Name).OrderBy(name => name, StringComparer.Ordinal));

        private static string ReadName(string path)
        {
            using var key = Registry.CurrentUser.OpenSubKey(Files + path);
            return key?.GetValue("MUIVerb") as string;
        }

        private static void AddCommand(string path)
        {
            SetValue(path, "MUIVerb", path.Split('\\').Last());
            SetValue(path + @"\command", "", "notepad.exe \"%1\"");
        }

        private static void SetValue(string path, string name, string value)
        {
            using var key = Registry.CurrentUser.CreateSubKey(Files + path);
            key.SetValue(name, value);
        }
    }
}
