using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Controls;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Copiar entradas y menús a otro menú, también entre el clásico y el moderno.</summary>
    internal static class CopyChecks
    {
        private const string Classes = @"Software\Classes\";
        private static readonly CopyDestination Files = new("Todos los archivos", false, MenuEditorMode.File);
        private static readonly CopyDestination Folders = new("Carpetas", false, MenuEditorMode.Folder);
        private static readonly CopyDestination Background = new("Fondo", false, MenuEditorMode.Background);
        private static readonly CopyDestination Desktop = new("Escritorio", false, MenuEditorMode.Background, true);
        private static readonly CopyDestination ModernFiles = new("Todos los archivos", true, MenuEditorMode.File);
        private static readonly CopyDestination ModernFolders = new("Carpetas", true, MenuEditorMode.Folder);

        public static void Run()
        {
            using var registry = new TestRegistry();
            using var folder = new TestFolder();
            AddCommand(@"*\shell\Suelta", "Suelta", "notepad.exe \"%1\"");
            SetValue(@"*\shell\Suelta", "AppliesTo", "System.FileName:*.txt");
            AddCommand(@"*\shell\Lote", "Lote", "C:\\Pruebas\\lote.cmd \"%1\"");
            foreach (string name in new[] { "uno", "dos" }) AddCommand(@"*\shell\Menu\shell\" + name, name, "notepad.exe \"%1\"");
            AddCommand(@"*\shell\Menu\shell\tres", "tres", "C:\\Pruebas\\tres.bat \"%1\" %*");
            AddCommand(@"*\shell\Menu\shell\nido\shell\hoja", "hoja", "notepad.exe");
            SetValue(@"*\shell\Menu", "MUIVerb", "Menu");
            SetValue(@"*\shell\Menu", "Icon", "shell32.dll,-4");
            SetValue(@"*\shell\Menu", "Extended", "");
            AddCommand(@"Directory\shell\Destino\shell\previo", "previo", "notepad.exe");
            SetValue(@"Directory\shell\Destino", "MUIVerb", "Destino");
            string before = Dump(@"*\shell");

            var context = new ModernServiceChecks.Context(folder.Path);
            var driver = ModernEditorChecks.CreateDriver(context);
            var window = driver.Window;
            driver.Set("isModernMenu", false);
            driver.Call("SetMode", MenuEditorMode.Extended);
            driver.Show();

            // De clásico a clásico.
            var source = driver.Find("Suelta");
            Check("Se copia a otro menú y queda elegida y pendiente", Copy(driver, source, Folders) && window.SelectedEntry.Name == "Suelta" && window.PendingCount == 1
                && !ReferenceEquals(window.SelectedEntry, source) && window.SelectedEntryScope == "Se aplica a: Carpetas" && Dump(@"*\shell") == before);
            driver.Call("UndoLastChange");
            Check("Se puede deshacer y rehacer", driver.Entries.All(entry => entry.Name != "Suelta") && window.PendingCount == 0 && Redo(driver) && window.PendingCount == 1);
            Save(driver);
            var saved = driver.Find("Suelta").RegistryMetadata.Locations[0];
            Check("Al guardar usa una clave nueva, con sus valores, y el original sigue igual", saved.ScopePath == @"Directory\shell" && saved.KeyName.StartsWith("ShellEd_")
                && Read(@"Directory\shell\" + saved.KeyName, "AppliesTo") is "System.FileName:*.txt" && Dump(@"*\shell") == before);

            Check("Dentro de un submenú", Copy(driver, driver.Find("Suelta"), Folders with { Menu = driver.Find("Destino") }) && window.OpenMenu.Name == "Destino" && driver.Names() == "previo,Suelta");
            Save(driver);
            Check("Y se guarda en él", RegistryMenuEntry.Read(MenuEditorMode.Folder, null).Single(entry => entry.Name == "Destino").Children.Count == 2);
            Check("Y de un submenú al primer nivel, sin repetir el nombre", Copy(driver, driver.Find("Suelta"), Folders) && window.SelectedEntry.Name == "Suelta - copia" && window.OpenMenu == null);
            Save(driver);

            var menu = Go(driver, Files).Find("Menu");
            Check("Un menú no se copia dentro de otro", !Copy(driver, menu, Folders with { Menu = menu }) && window.StatusText.Contains("un único nivel"));
            Check("Un menú se copia con su contenido", Copy(driver, menu, Desktop) && window.SelectedEntry.Children.Count == 3 && window.SelectedEntryScope == "Se aplica a: Solo el Escritorio"
                && window.SelectedEntry.IsExtended);
            Save(driver);
            var copied = driver.Find("Menu").RegistryMetadata.Locations[0];
            using (var children = Registry.CurrentUser.OpenSubKey(Classes + copied.ScopePath + "\\" + copied.KeyName + @"\shell"))
            {
                Check("Con claves nuevas y sin sus submenús anidados", copied.ScopePath == RegistryMenuEntry.DesktopScope && children.SubKeyCount == 3
                    && children.GetSubKeyNames().All(name => name.StartsWith("ShellEd_")) && Dump(@"*\shell") == before);
            }
            var plan = MenuEntryCopy.Create(menu, Background);
            Check("Avisa de %1 en un fondo y de los anidados", plan.Notes.Count(note => note.Contains("usa %1")) == 3 && plan.Notes.Any(note => note.Contains("anidados")) && plan.Excluded.Count == 0);
            Check("El submenú de otro menú se elige aunque no esté abierto", Go(driver, Files) != null && Copy(driver, driver.Find("Suelta"),
                Folders with { Menu = ((IEnumerable<MenuEntry>)driver.Call("GetCopyMenus", Folders)).Single(entry => entry.Name == "Destino") }) && window.OpenMenu?.Name == "Destino");
            driver.Call("DiscardPendingChanges");

            // De clásico a moderno.
            Go(driver, Files);
            Check("Sin certificado no se copia al moderno", !Copy(driver, driver.Find("Suelta"), ModernFiles) && window.StatusText.Contains("Para copiar al menú moderno, instala o renueva el certificado de ShellEd desde «Configuración».") && window.IsClassicMenu);
            context.Service.InstallCertificate(null, CancellationToken.None);
            Check("Un .cmd tampoco", !Copy(driver, driver.Find("Lote"), ModernFiles) && window.StatusText.Contains(".cmd") && window.IsClassicMenu && window.PendingCount == 0);
            plan = MenuEntryCopy.Create(driver.Find("Suelta"), ModernFolders);
            Check("Avisa de lo que el moderno no tiene", plan.Notes.Any(note => note.Contains("avanzadas")) && plan.Error == null);
            menu = driver.Find("Menu");
            plan = MenuEntryCopy.Create(menu, ModernFolders);
            Check("De un menú dice qué se queda fuera antes de copiar", plan.Excluded.Count == 2 && plan.Excluded[0].StartsWith("«tres»: ") && plan.Entry.Children.Count == 2
                && plan.Notes.Any(note => note.Contains("Mayús")));
            CheckDialog(driver, menu);
            Check("Y copia lo demás", Copy(driver, menu, ModernFolders) && window.IsModernMenu && window.SelectedEntry is OwnModernMenuEntry && window.StatusText.Contains("no se han copiado: 2")
                && window.SelectedEntryScope == "Se aplica a: Carpetas" && context.Titles() == "" && Dump(@"*\shell") == before);
            Save(driver);
            Check("Se guarda con su contenido", context.Titles() == "1:Menu" && string.Join(",", context.Storage.Load(out _)[0].Node.Children.Select(child => child.Title)) == "dos,uno");

            // De moderno a moderno y a clásico.
            var modern = driver.Find("Menu");
            driver.Call("SetPlacement", ModernPlacement.MainMenu);
            Save(driver);
            Check("Entre menús modernos usa otro hueco y conserva dónde sale", Copy(driver, modern, ModernFiles) && window.IsPlacedInMainMenu && window.SelectedEntry.Badge == null
                && Saved(driver) && context.Titles() == "1:Menu,2:Menu");
            Check("Un comando moderno se copia a un submenú clásico", Copy(driver, driver.Find("Menu").Children[0], Folders with { Menu = ((IEnumerable<MenuEntry>)driver.Call("GetCopyMenus", Folders)).Single(entry => entry.Name == "Destino") })
                && window.IsClassicMenu && window.SelectedEntry is RegistryMenuEntry && Saved(driver));
            plan = MenuEntryCopy.Create(modern, Background);
            Check("Del moderno al clásico avisa del sitio y de %1", plan.Notes.Any(note => note.Contains("extensiones")) && plan.Notes.Count(note => note.Contains("usa %1")) == 2);
            Check("Un menú moderno se copia al clásico", Copy(driver, modern, Background) && window.SelectedEntry.Children.Count == 2 && !window.SelectedEntry.IsExtended && Saved(driver)
                && RegistryMenuEntry.Read(MenuEditorMode.Background, null).Single(entry => entry.Name == "Menu").Children.Count == 2);

            RunOtherType(driver);
            Go(driver, Files);
            context.Service.Save(Enumerable.Range(0, ModernMenuSlots.Count).Select(index => (index < 2 ? index + 1 : 0,
                new ModernMenuNode { Title = "Entrada " + index, Executable = "notepad.exe" })).ToList());
            driver.Call("LoadModernEntries");
            Check("Sin huecos libres no se copia", !Copy(driver, driver.Find("Suelta"), ModernFiles) && window.StatusText.Contains("No quedan huecos") && window.IsClassicMenu);
            Check("El original no ha cambiado en ningún momento", Dump(@"*\shell") == before);
            driver.ClearHistory();
        }

        /// <summary>El botón copia siempre al mismo sitio del otro tipo de menú.</summary>
        private static void RunOtherType(WindowDriver driver)
        {
            var window = driver.Window;
            bool Copies(MenuEntry source)
            {
                bool copied = (bool)driver.Call("CopyToOtherType", source);
                driver.Show();
                return copied;
            }

            Go(driver, Folders);
            Check("En el clásico el botón copia al moderno", window.CopyText == "Copiar al moderno" && Copies(driver.Find("Destino")) && window.IsModernMenu
                && window.SelectedEntryScope == "Se aplica a: Carpetas" && window.SelectedEntry.IsMenu && Saved(driver));
            int count = driver.Find("Destino").Children.Count;
            Check("En el moderno, al clásico, y un elemento va al submenú del mismo nombre", window.CopyText == "Copiar al clásico"
                && Copies(driver.Find("Destino").Children[0]) && window.IsClassicMenu && window.OpenMenu?.Name == "Destino" && window.PendingCount == 1);
            driver.Call("UndoLastChange");
            driver.Close();
            var source = driver.Entries.First(entry => !entry.IsMenu && entry.CanEdit);
            driver.Rename(source.Name, "Sin guardar");
            driver.Answer = System.Windows.MessageBoxResult.Cancel;
            Check("Si hay cambios sin guardar pregunta, y «Cancelar» no copia", !Copies(source) && window.IsClassicMenu && window.PendingCount == 1);
            driver.Answer = null;
            driver.Call("DiscardPendingChanges");
        }

        private static void CheckDialog(WindowDriver driver, MenuEntry menu)
        {
            var places = (List<CopyDestination>)driver.Call("GetCopyDestinations");
            CopyEntryDialog Create(MenuEntry source) => new(source, Files, places,
                place => (IEnumerable<MenuEntry>)driver.Call("GetCopyMenus", place), place => (string)driver.Call("GetCopyBlock", place));
            var dialog = Create(menu);
            var button = (Button)dialog.FindName("CopyButton");
            string Text() => ((TextBlock)dialog.FindName("Message")).Text;
            Check("El cuadro propone otro menú del mismo tipo", !dialog.Destination.IsModern && !dialog.Destination.IsSameMenu(Files) && !((ComboBox)dialog.FindName("Menus")).IsEnabled && button.IsEnabled);
            ((RadioButton)dialog.FindName("ModernRadio")).IsChecked = true;
            Check("Y enseña lo que se queda fuera", dialog.Destination.IsModern && Text().Contains("Se quedan fuera") && Text().Contains("«tres»") && button.IsEnabled);
            dialog = Create(driver.Find("Lote"));
            ((RadioButton)dialog.FindName("ModernRadio")).IsChecked = true;
            Check("Si no se puede copiar, lo explica y no deja", Text().StartsWith("No se puede copiar: el menú moderno no admite") && !((Button)dialog.FindName("CopyButton")).IsEnabled);
        }

        private static bool Copy(WindowDriver driver, MenuEntry source, CopyDestination destination)
        {
            bool copied = (bool)driver.Call("CopyEntry", source, destination);
            driver.Show();
            return copied;
        }

        private static WindowDriver Go(WindowDriver driver, CopyDestination destination)
        {
            driver.Call("OpenDestination", destination);
            driver.Show();
            return driver;
        }

        private static bool Redo(WindowDriver driver)
        {
            driver.Call("RedoLastChange");
            return true;
        }

        private static bool Saved(WindowDriver driver)
        {
            Save(driver);
            return true;
        }

        private static void Save(WindowDriver driver)
        {
            if (!(bool)driver.Call("SaveChanges")) throw new InvalidOperationException("Sin guardar: " + driver.Pending());
            driver.Show();
        }

        private static void AddCommand(string path, string name, string command)
        {
            SetValue(path, "MUIVerb", name);
            SetValue(path + @"\command", "", command);
        }

        private static void SetValue(string path, string name, string value)
        {
            using var key = Registry.CurrentUser.CreateSubKey(Classes + path);
            key.SetValue(name, value);
        }

        private static object Read(string path, string name)
        {
            using var key = Registry.CurrentUser.OpenSubKey(Classes + path);
            return key?.GetValue(name);
        }

        private static string Dump(string path)
        {
            using var key = Registry.CurrentUser.OpenSubKey(Classes + path);
            return string.Join(";", key.GetValueNames().Order().Select(name => name + "=" + key.GetValue(name)))
                + "{" + string.Join("|", key.GetSubKeyNames().Order().Select(name => name + ":" + Dump(path + "\\" + name))) + "}";
        }
    }
}
