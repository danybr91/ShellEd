using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Un solo nivel de submenú: los anidados no se muestran ni se crean, y los que existan no se alteran.</summary>
    internal static class SubmenuChecks
    {
        private const string Files = @"Software\Classes\*\shell\";
        private const string Children = Files + @"Con anidado\shell\";
        private const string Nested = Children + "b-anidado";

        public static void Run()
        {
            using var registry = new TestRegistry();
            AddCommand(Files + "Suelta");
            AddCommand(Files + @"Simple\shell\uno");
            AddCommand(Children + "a-primero");
            AddCommand(Nested + @"\shell\hoja\shell\fondo");
            AddCommand(Children + "c-ultimo");
            AddCommand(Files + @"Solo anidado\ExtendedSubCommandsKey\Shell\interior\ExtendedSubCommandsKey\Shell\hoja");
            SetValue(Children + "d-lista", "SubCommands", "uno;dos");
            SetValue(Children + "e-referencia", "ExtendedSubCommandsKey", "Otra clave");
            AddCommand(Children + "e-referencia");
            // Ajenos a ShellEd: sirven para comprobar que no se tocan.
            SetValue(Nested, "Icon", "%SystemRoot%\\system32\\shell32.dll,-4", RegistryValueKind.ExpandString);
            SetValue(Nested, "Dato", new byte[] { 1, 2, 3 }, RegistryValueKind.Binary);
            foreach (var (key, name) in new[]
            {
                ("Suelta", "Suelta"), ("Simple", "Simple"), (@"Simple\shell\uno", "uno"), ("Con anidado", "Con anidado"),
                (@"Con anidado\shell\a-primero", "primero"), (@"Con anidado\shell\b-anidado", "anidado"),
                (@"Con anidado\shell\c-ultimo", "ultimo"), ("Solo anidado", "Solo anidado")
            })
            {
                SetValue(Files + key, "MUIVerb", name);
            }
            string nested = Dump(Nested), list = Dump(Children + "d-lista"), reference = Dump(Children + "e-referencia");
            const string Inner = Files + @"Solo anidado\ExtendedSubCommandsKey";
            string only = Dump(Inner);
            bool IsIntact() => Dump(Nested) == nested && Dump(Children + "d-lista") == list
                && Dump(Children + "e-referencia") == reference && Dump(Inner) == only;

            var driver = new WindowDriver();
            driver.Set("isModernMenu", false);
            driver.Call("SetMode", MenuEditorMode.Extended);
            driver.Show();
            Check("En el primer nivel se ofrece «Añadir menú»", IsMenuOffered(driver));
            driver.Call("AddNewEntry", NewMenu());
            Check("En el primer nivel se crea un menú", driver.Entries.Any(entry => entry.Name == "Nuevo menú"));
            driver.Call("UndoLastChange");
            driver.ClearHistory();

            driver.Open("Con anidado");
            Check("Los submenús anidados no están en la lista", driver.Names() == "primero,ultimo");
            Check("Tampoco en la vista previa", string.Join(",", driver.Get<ObservableCollection<MenuEntry>>("previewMenuEntries")
                .Where(entry => !entry.IsSeparator).Select(entry => entry.Name)) == "primero,ultimo");
            Check("Dentro de un submenú no se ofrece «Añadir menú»", !IsMenuOffered(driver));
            driver.Call("AddNewEntry", NewMenu());
            Check("Dentro de un submenú no se crea otro", driver.Entries.Count == 2 && !driver.Window.CanUndo);

            driver.Find("primero").Name = "primero cambiado";
            Save(driver);
            Check("Al guardar un cambio en el menú no se alteran",
                ReadName(Children + "a-primero") == "primero cambiado" && IsIntact());
            driver.Selected = driver.Find("ultimo");
            driver.Call("MoveSelected", -1);
            Check("Un comando del submenú se puede mover", driver.Names() == "ultimo,primero cambiado");
            Save(driver);
            Check("Al reordenar no se alteran", IsIntact());
            driver.Call("DuplicateSelectedEntry");
            Save(driver);
            Check("Al duplicar un comando no se alteran", driver.Entries.Count == 3 && IsIntact());
            foreach (var entry in driver.Entries.ToList()) driver.Entries.Remove(entry);
            Save(driver);
            Check("Al quitar todo lo visible se conservan y el menú sigue siendo válido", IsIntact()
                && Registry.CurrentUser.OpenSubKey(Children + "a-primero") == null
                && MenuEntryValidator.TryValidate(new[] { Modes(driver)[MenuEditorMode.File] }, out _));
            driver.Call("CloseSubmenu");
            driver.Show();

            AddCommand(Children + "a-primero");
            driver.Call("ReloadEntriesFromRegistry");
            driver.Show();
            driver.ClearHistory();
            driver.Selected = driver.Find("Con anidado");
            driver.Call("DuplicateSelectedEntry");
            Save(driver);
            var copy = driver.Find("Con anidado - copia").RegistryMetadata?.Locations[0];
            using (var children = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{copy?.ScopePath}\{copy?.KeyName}\shell"))
            {
                Check("La copia de un menú no lleva los submenús anidados",
                    children?.SubKeyCount == 1 && children.OpenSubKey(children.GetSubKeyNames()[0] + @"\command") != null);
            }
            Check("Al duplicar el menú no se altera el original", IsIntact());

            driver.Find("Suelta").Name = "Suelta cambiada";
            Save(driver);
            Check("Al guardar otra entrada no se alteran", IsIntact());
            driver.Selected = driver.Find("Simple");
            driver.Call("MoveSelected", 1);
            Save(driver);
            Check("Al reordenar el primer nivel no se alteran", IsIntact());
            Modes(driver)[MenuEditorMode.File].Remove(driver.Find("Suelta cambiada"));
            Save(driver);
            Check("Al quitar otra entrada no se alteran", IsIntact() && Registry.CurrentUser.OpenSubKey(Files + "Suelta") == null);

            string whole = Dump(Files + "Con anidado");
            Modes(driver)[MenuEditorMode.File].Remove(driver.Find("Con anidado"));
            Save(driver);
            var removed = RemovedEntryStore.Load().Where(entry => entry.Name == "Con anidado").ToList();
            Check("Al quitar el menú, desaparece entero con una sola copia",
                removed.Count == 1 && Registry.CurrentUser.OpenSubKey(Files + "Con anidado") == null);
            RemovedEntryStore.Restore(removed[0]);
            Check("Al recuperarlo vuelve completo, con sus anidados", Dump(Files + "Con anidado") == whole && IsIntact());
            driver.ClearHistory();
        }

        /// <summary>Quitar se aplica al momento, sin guardar ni perder los cambios de otras entradas.</summary>
        public static void RunRemoval()
        {
            using var registry = new TestRegistry();
            foreach (string name in new[] { "Primera", "Segunda", "Tercera" }) AddCommand(Files + name);
            foreach (string name in new[] { "uno", "dos", "tres" })
            {
                AddCommand(Files + @"Menu\shell\" + name);
                SetValue(Files + @"Menu\shell\" + name, "MUIVerb", name);
            }
            SetValue(Files + "Menu", "MUIVerb", "Menu");
            bool Exists(string path)
            {
                using var key = Registry.CurrentUser.OpenSubKey(Files + path);
                return key != null;
            }

            var driver = new WindowDriver();
            var window = driver.Window;
            driver.Set("isModernMenu", false);
            driver.Call("SetMode", MenuEditorMode.Extended);
            driver.Show();
            driver.Selected = driver.Find("Primera");
            driver.Call("Remove_Click", null, null);
            Check("En el clásico se quita ya y no queda nada pendiente", !Exists("Primera") && !window.CanUndo && driver.Entries.All(entry => entry.Name != "Primera"));
            window.SelectedEntry = driver.Find("Segunda");
            Check("Después se puede elegir otra entrada sin guardar", window.SelectedEntry?.Name == "Segunda");
            window.SelectedEntry.Name = "Segunda cambiada";
            driver.Call("Remove_Click", null, null);
            Check("Lo quitado se lleva sus cambios y la copia es la guardada", !Exists("Segunda") && !window.CanUndo
                && RemovedEntryStore.Load().Any(entry => entry.Name == "Segunda"));

            driver.Open("Menu");
            driver.Selected = driver.Find("uno");
            window.SelectedEntry.Name = "uno pendiente";
            driver.Selected = driver.Find("dos");
            driver.Call("MoveSelected", -1);
            driver.Selected = driver.Find("tres");
            driver.Call("Remove_Click", null, null);
            using (var key = Registry.CurrentUser.OpenSubKey(Files + @"Menu\shell\uno"))
            {
                Check("En un submenú se quita ya, y lo pendiente de otros no se guarda", !Exists(@"Menu\shell\tres") && key.GetValue("MUIVerb") is "uno" && window.CanUndo);
            }
            string pending = driver.Names();
            driver.Call("UndoLastChange");
            driver.Call("UndoLastChange");
            Check($"Lo pendiente se deshace sin que vuelva lo quitado ({pending})", !window.CanUndo && driver.Entries.Count == 2 && driver.Entries.Any(entry => entry.Name == "uno"));
            driver.Call("RedoLastChange");
            driver.Call("RedoLastChange");
            Check("Y se rehace", driver.Names() == pending);
            Save(driver);
            driver.Call("ReloadEntriesFromRegistry");
            Check("Al guardar queda lo pendiente", driver.Entries.Count == 2 && driver.Entries.Any(entry => entry.Name == "uno pendiente"));
            foreach (var entry in driver.Entries.ToList())
            {
                driver.Selected = entry;
                driver.Call("Remove_Click", null, null);
            }
            driver.Call("CloseSubmenu");
            using (var key = Registry.CurrentUser.OpenSubKey(Files + "Menu"))
            {
                Check("El menú que se queda vacío se oculta en el momento", key.GetValue("ShellEdEmptyMenu") is 1 && driver.Find("Menu").IsEmptyMenu
                    && !window.CanUndo && RemovedEntryStore.Load().Count == 5);
            }
            foreach (var entry in RemovedEntryStore.Load()) RemovedEntryStore.Restore(entry);
            driver.Call("ReloadEntriesFromRegistry");
            driver.Show();
            Check("Todo se puede recuperar", Exists("Primera") && Exists("Segunda") && driver.Find("Menu").Children.Count == 3 && !driver.Find("Menu").IsEmptyMenu);
            driver.ClearHistory();
        }

        /// <summary>Un menú vacío se guarda, Windows no lo muestra y aparece al añadirle un comando.</summary>
        public static void RunEmpty()
        {
            using var registry = new TestRegistry();
            string sample = System.IO.Path.GetTempPath().TrimEnd('\\');
            bool Shown(string name) => WindowsMenuEntry.ReadFolderAsync(sample, IntPtr.Zero, true).GetAwaiter().GetResult().Any(entry => entry.Name == name);
            const string Folders = @"Software\Classes\Directory\shell\";
            AddCommand(Folders + @"Ajeno\shell\uno");
            SetValue(Folders + "Ajeno", "MUIVerb", "Menú ajeno");
            SetValue(Folders + "Ajeno", "ExtendedSubCommandsKey", @"Directory\shell\Ajeno");
            Registry.CurrentUser.CreateSubKey(Folders + @"Sin marca\ExtendedSubCommandsKey\Shell").Dispose();
            SetValue(Folders + "Sin marca", "MUIVerb", "Sin marca");
            SetValue(Folders + "Sin marca", "ExtendedSubCommandsKey", @"Directory\shell\Sin marca\ExtendedSubCommandsKey");
            Console.WriteLine($"     Windows muestra un menú vacío sin marcar: {Shown("Sin marca")}; uno con comandos: {Shown("Menú ajeno")}");
            Registry.CurrentUser.DeleteSubKeyTree(Folders + "Sin marca");

            var driver = new WindowDriver();
            driver.Set("isModernMenu", false);
            driver.Call("SetContextTarget", MenuEditorMode.Folder, false, false);
            driver.Show();
            driver.Call("AddNewEntry", NewMenu());
            Check("Un menú vacío es válido", MenuEntryValidator.TryValidate(Modes(driver).Values, out _) && driver.Window.SelectedEntry.IsEmptyMenu);
            Save(driver);
            driver.Call("ReloadEntriesFromRegistry");
            var menu = driver.Find("Nuevo menú");
            string path = @"Software\Classes\Directory\shell\" + menu.RegistryMetadata.Locations[0].KeyName;
            Check("Se guarda, y Windows no lo muestra", menu.IsEmptyMenu && !Shown("Nuevo menú"));
            Check("ShellEd lo sigue mostrando", RegistryMenuEntry.HasPreviewChanges(menu));

            driver.Open("Nuevo menú");
            driver.Call("AddCommand_Click", null, null);
            driver.Window.SelectedEntry.Name = "Dentro";
            driver.Window.SelectedEntry.Executable = "notepad.exe";
            Save(driver);
            using (var key = Registry.CurrentUser.OpenSubKey(path))
            {
                Check("Al añadir un comando sale en Windows, sin restos de la marca", Shown("Nuevo menú") && !menu.IsEmptyMenu
                    && !key.GetValueNames().Any(name => name is "ShellEdEmptyMenu" or "ProgrammaticAccessOnly"));
            }
            driver.Entries.RemoveAt(0);
            menu.RegistryMetadata.Locations[0].OriginalChildren.Clear();
            Save(driver);
            Check("Al quedarse vacío deja de salir", menu.IsEmptyMenu && !Shown("Nuevo menú"));
            RemovedEntryStore.Restore(RemovedEntryStore.Load().Single(entry => entry.Name == "Dentro"));
            Check("Al recuperar su comando vuelve a salir", Shown("Nuevo menú"));
            Check("Los menús ajenos no cambian", Shown("Menú ajeno") && Registry.CurrentUser.OpenSubKey(Folders + "Ajeno").GetValue("ShellEdEmptyMenu") == null);
            driver.ClearHistory();
        }

        private static void AddCommand(string path) => SetValue(path + @"\command", "", "notepad.exe \"%1\"");

        private static void SetValue(string path, string name, object value, RegistryValueKind kind = RegistryValueKind.String)
        {
            using var key = Registry.CurrentUser.CreateSubKey(path);
            key.SetValue(name, value, kind);
        }

        private static string ReadName(string path)
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            return key?.GetValue("MUIVerb") as string;
        }

        /// <summary>Contenido completo de una clave, para comprobar que sigue igual.</summary>
        private static string Dump(string path)
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            if (key == null) return null;
            var values = key.GetValueNames().OrderBy(name => name, StringComparer.Ordinal).Select(name =>
            {
                object value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                return $"{name}={key.GetValueKind(name)}:{(value is byte[] bytes ? Convert.ToHexString(bytes) : value)}";
            });
            return string.Join(";", values) + "{" + string.Join("|", key.GetSubKeyNames().OrderBy(name => name, StringComparer.Ordinal)
                .Select(name => name + ":" + Dump(path + "\\" + name))) + "}";
        }

        private static Dictionary<MenuEditorMode, ObservableCollection<MenuEntry>> Modes(WindowDriver driver) =>
            driver.Get<Dictionary<MenuEditorMode, ObservableCollection<MenuEntry>>>("entriesByMode");

        private static void Save(WindowDriver driver)
        {
            RegistryMenuEntry.SaveAll(Modes(driver), false);
            driver.ClearHistory();
        }

        private static RegistryMenuEntry NewMenu() => new() { Name = "Nuevo menú", Kind = MenuEntryKind.Menu };

        private static bool IsMenuOffered(WindowDriver driver)
        {
            driver.Call("AddEntryMenu_Opened", null, null);
            return ((MenuItem)driver.Window.FindName("AddMenuItem")).Visibility == Visibility.Visible;
        }
    }
}
