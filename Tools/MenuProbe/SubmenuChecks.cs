using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Un solo nivel de submenú: no se crean ni se mueven otros, y los que ya existan se conservan.</summary>
    internal static class SubmenuChecks
    {
        private const string Files = @"Software\Classes\*\shell\";
        private const string Nested = Files + @"Con anidado\shell\b-anidado\shell\hoja\command";

        public static void Run()
        {
            using var registry = new TestRegistry();
            AddCommand(Files + @"Simple\shell\uno");
            AddCommand(Files + @"Con anidado\shell\a-primero");
            AddCommand(Files + @"Con anidado\shell\b-anidado\shell\hoja");
            AddCommand(Files + @"Con anidado\shell\c-ultimo");
            foreach (var (key, name) in new[]
            {
                ("Simple", "Simple"), (@"Simple\shell\uno", "uno"), ("Con anidado", "Con anidado"),
                (@"Con anidado\shell\a-primero", "primero"), (@"Con anidado\shell\b-anidado", "anidado"),
                (@"Con anidado\shell\b-anidado\shell\hoja", "hoja"), (@"Con anidado\shell\c-ultimo", "ultimo")
            })
            {
                using var entry = Registry.CurrentUser.CreateSubKey(Files + key);
                entry.SetValue("MUIVerb", name);
            }

            var driver = new WindowDriver();
            driver.Show();
            Check("Un menú sencillo se puede duplicar", CanDuplicate(driver, "Simple"));
            Check("Un menú con submenús no se puede duplicar", !CanDuplicate(driver, "Con anidado"));
            Check("Los menús del primer nivel se pueden mover", driver.Window.CanMoveSelection);
            Check("En el primer nivel se ofrece «Añadir menú»", IsMenuOffered(driver));
            driver.Call("AddNewEntry", NewMenu());
            Check("En el primer nivel se crea un menú", driver.Entries.Any(entry => entry.Name == "Nuevo menú"));
            driver.Call("UndoLastChange");
            driver.ClearHistory();

            driver.Open("Con anidado");
            Check("Se muestra el submenú anidado", driver.Names() == "primero,anidado,ultimo");
            Check("Dentro de un submenú no se ofrece «Añadir menú»", !IsMenuOffered(driver));
            driver.Call("AddNewEntry", NewMenu());
            Check("Dentro de un submenú no se crea otro", driver.Entries.Count == 3 && !driver.Window.CanUndo);
            Check("El anidado no se puede duplicar", !CanDuplicate(driver, "anidado"));
            Check("El anidado no se puede mover", !driver.Window.CanMoveSelection);
            driver.Call("DuplicateSelectedEntry");
            driver.Call("MoveSelected", 1);
            driver.Call("MoveSelected", -1);
            Drag(driver, "anidado", "primero");
            Drag(driver, "primero", "anidado");
            Check("Duplicar, mover o arrastrar el anidado no hace nada",
                driver.Names() == "primero,anidado,ultimo" && !driver.Window.CanUndo);

            Check("Un comando del submenú se puede duplicar y mover",
                CanDuplicate(driver, "primero") && driver.Window.CanMoveSelection);
            driver.Call("MoveSelected", 1);
            Check("Al mover un comando, el anidado no cambia de sitio", driver.Names() == "ultimo,anidado,primero");
            driver.Call("UndoLastChange");
            Drag(driver, "ultimo", "primero");
            Check("Al arrastrar un comando, el anidado no cambia de sitio", driver.Names() == "ultimo,anidado,primero");
            driver.Call("UndoLastChange");
            driver.ClearHistory();

            driver.Open("anidado");
            Check("El anidado se puede abrir", driver.Names() == "hoja");
            driver.Selected = driver.Find("hoja");
            driver.Selected.Name = "hoja cambiada";
            driver.Call("CloseSubmenu");
            driver.Find("primero").Name = "primero cambiado";
            RegistryMenuEntry.SaveAll(driver.Get<System.Collections.Generic.Dictionary<MenuEditorMode,
                ObservableCollection<MenuEntry>>>("entriesByMode"), false);
            using (var leaf = Registry.CurrentUser.OpenSubKey(Nested))
            using (var name = Registry.CurrentUser.OpenSubKey(Nested.Replace(@"\command", string.Empty)))
            {
                Check("Al guardar se conserva el anidado con su comando", leaf?.GetValue("") as string == "notepad.exe \"%1\"");
                Check("El contenido del anidado se puede editar", name?.GetValue("MUIVerb") as string == "hoja cambiada");
            }
            driver.ClearHistory();
        }

        private static void AddCommand(string path)
        {
            using var command = Registry.CurrentUser.CreateSubKey(path + @"\command");
            command.SetValue("", "notepad.exe \"%1\"");
        }

        private static RegistryMenuEntry NewMenu() => new() { Name = "Nuevo menú", Kind = MenuEntryKind.Menu };

        private static bool CanDuplicate(WindowDriver driver, string name)
        {
            driver.Selected = driver.Find(name);
            return driver.Window.CanDuplicateSelection;
        }

        private static bool IsMenuOffered(WindowDriver driver)
        {
            driver.Call("AddEntryMenu_Opened", null, null);
            return ((MenuItem)driver.Window.FindName("AddMenuItem")).Visibility == Visibility.Visible;
        }

        private static void Drag(WindowDriver driver, string source, string target)
        {
            var (from, to) = (driver.Find(source), driver.Find(target));
            driver.Call("PreviewMenuControl_MoveRequested", null,
                new MenuEntryMoveRequestedEventArgs(from, to, driver.Entries.IndexOf(from) < driver.Entries.IndexOf(to)));
        }
    }
}