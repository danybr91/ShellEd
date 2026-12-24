using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Los cambios de un menú son temporales hasta guardarlo, y entonces su historial empieza de nuevo.</summary>
    internal static class PendingChecks
    {
        private const string Files = @"Software\Classes\*\shell\";
        private const string Shared = @"Software\Classes\AllFilesystemObjects\shell\";
        private const string Texts = @"Software\Classes\SystemFileAssociations\.txt\shell\";

        public static void RunClassic()
        {
            using var registry = new TestRegistry();
            foreach (string name in new[] { "Primera", "Segunda", "Tercera", @"Menu\shell\uno", @"Menu\shell\dos", @"Menu\shell\tres" }) AddCommand(name);
            SetValue("Menu", "MUIVerb", "Menu");
            var driver = CreateClassic();
            var window = driver.Window;
            string start = SubmenuChecks.Dump(Files.TrimEnd('\\'));
            Check("Al empezar no hay nada pendiente", window.PendingCount == 0 && window.SaveMenuText == "Guardar menú" && !window.HasHistory);

            driver.Rename("Primera", "Primera A");
            driver.Rename("Primera A", "Primera B");
            driver.Rename("Segunda", "Segunda B");
            driver.Open("Menu");
            driver.Rename("uno", "uno B");
            Check("Se cambia de elemento y de submenú sin preguntar", window.PendingCount == 3 && window.SaveMenuText == "Guardar menú (3)");
            Check("Los cambios seguidos del mismo campo cuentan como uno", string.Join("|", driver.History.Texts)
                == "Nombre cambiado a «Primera B»|Nombre cambiado a «Segunda B»|Nombre cambiado a «uno B»");
            driver.Close();
            Check("Cada elemento pendiente queda marcado, y el menú que lo contiene", Pending(driver) == "Menu,Primera B,Segunda B"
                && driver.Find("Primera B").PendingNote == "Tiene cambios sin guardar");
            driver.Undo();
            Check("Deshacer abre el submenú del cambio y elige su elemento", window.SelectedEntry?.Name == "uno" && driver.Names().Contains("dos"));
            driver.Undo();
            Check("Y sigue con el del primer nivel", window.SelectedEntry?.Name == "Segunda" && window.PendingCount == 1);
            driver.Redo(2);
            Check("Rehacer recorre el mismo camino", window.SelectedEntry?.Name == "uno B" && window.PendingCount == 3);
            driver.Close();

            Check("Quitar es temporal", Removes(driver, "Tercera") && Removes(driver, "Menu") && driver.Names() == "Primera B,Segunda B" && window.PendingCount == 4
                && SubmenuChecks.Dump(Files.TrimEnd('\\')) == start && RemovedEntryStore.Load().Count == 0);
            driver.Undo(2);
            Check("Un menú quitado vuelve con su contenido y sus cambios", driver.Find("Menu").Children.Count == 3 && driver.Find("Menu").Children.Any(entry => entry.Name == "uno B")
                && window.PendingCount == 3 && driver.Entries.Count == 4);
            driver.Undo(3);
            Check("Se deshace todo, hasta el principio", window.PendingCount == 0 && !window.CanUndo && SubmenuChecks.Dump(Files.TrimEnd('\\')) == start);
            driver.Redo(5);
            driver.Undo();
            Check("«Guardar menú» guarda todo a la vez", driver.Save() && ReadName("Primera") == "Primera B" && ReadName(@"Menu\shell\uno") == "uno B"
                && !Exists("Tercera") && window.PendingCount == 0 && RemovedEntryStore.Load().Single().Name == "Tercera");
            Check("Guardar vacía el historial, también lo que se podía rehacer", !window.HasHistory && driver.History.Texts.Count == 0
                && window.StatusText.Contains("«Entradas quitadas»"));
            driver.Undo();
            Check("Después no se deshace nada", window.PendingCount == 0 && driver.Entries.Count == 3);
            Recover(driver, RemovedEntryStore.Load().Single());
            driver.Rename("Primera B", "Primera");
            driver.Rename("Segunda B", "Segunda");
            driver.Open("Menu");
            driver.Rename("uno B", "uno");
            driver.Close();
            Check("Lo quitado se recupera de su copia, con su contenido", driver.Save() && Exists(@"Tercera\command") && ReadName("Tercera") == "Tercera" && RemovedEntryStore.Load().Count == 0);
            Check("Al dejarlo todo como al principio y guardar, el Registro queda igual", WithoutOrder(SubmenuChecks.Dump(Files.TrimEnd('\\'))) == WithoutOrder(start) && window.PendingCount == 0);

            // Quitar un menú guardado con contenido y recuperarlo.
            driver.Open("Menu");
            driver.Selected = driver.Find("tres");
            driver.Call("MoveSelected", -1);
            driver.Close();
            driver.Save();
            string inside = string.Join(",", driver.Find("Menu").Children.Select(entry => entry.Name));
            driver.Remove("Menu");
            Check("Un menú guardado se quita entero al guardar", driver.Save() && !Exists("Menu") && RemovedEntryStore.Load().Count == 1);
            Recover(driver, RemovedEntryStore.Load().Single());
            Check("Y al recuperarlo vuelve completo y en su orden", driver.Save() && string.Join(",", Load("Menu").Children.Select(entry => entry.Name)) == inside
                && RemovedEntryStore.Load().Count == 0);
            driver.Close();
            driver.Open("Menu");
            driver.Remove("uno");
            driver.Close();
            driver.Remove("Menu");
            Check("De un menú quitado se guarda una sola copia", driver.Save() && RemovedEntryStore.Load().Count == 1);
            Recover(driver, RemovedEntryStore.Load().Single());
            Check("Que está completa, también con lo que se quitó antes", driver.Save() && Load("Menu").Children.Count == 3 && window.PendingCount == 0);
            driver.Close();
            driver.Open("Menu");
            driver.Remove("uno");
            driver.Save();
            Check("Un comando de un submenú se quita al guardar", Load("Menu").Children.Count == 2 && !Exists(@"Menu\shell\uno"));
            Recover(driver, RemovedEntryStore.Load().Single());
            Check("Y se recupera dentro de él", driver.Save() && Load("Menu").Children.Count == 3 && window.OpenMenu?.Name == "Menu");
            driver.Close();

            RunFilledMenu(driver);
            RunFailures(driver);
            RunQuestions(driver);
            RunMoves(driver);
            driver.ClearHistory();
        }

        /// <summary>Lo que no se puede guardar, y lo que ha cambiado otro programa.</summary>
        private static void RunFailures(WindowDriver driver)
        {
            var window = driver.Window;
            driver.Close();
            driver.Rename("Segunda", "Segunda C");
            driver.AddCommand("Sin programa", "");
            Check("«Guardar menú» avisa si algo falla", !driver.Save() && driver.Error.Contains("Sin programa") && !driver.Error.Contains("Segunda"));
            Check("Lo demás se guarda y lo que falla sigue pendiente con su error", ReadName("Segunda") == "Segunda C" && Pending(driver) == "Sin programa"
                && driver.Find("Sin programa").PendingNote.StartsWith("No se pudo guardar: ") && window.SelectedEntry.SaveError != null);
            window.SelectedEntry.Executable = "notepad.exe";
            Check("Al corregirlo se borra el error y se puede guardar", window.SelectedEntry.SaveError == null && driver.Save() && window.PendingCount == 0);
            driver.Remove("Sin programa");
            driver.Save();

            driver.Rename("Primera", "Primera C");
            SetValue("Primera", "MUIVerb", "De otro");
            Check("Si otro programa la ha cambiado, no se pisa sin avisar", !driver.Save() && driver.Question.Contains("Primera C") && ReadName("Primera") == "De otro" && window.PendingCount == 1);
            driver.Overwrites = true;
            Check("Y se sustituye si se confirma", driver.Save() && ReadName("Primera") == "Primera C");
            driver.Overwrites = false;
            driver.Remove("Primera C");
            SetValue("Primera", "MUIVerb", "De otro");
            Check("Tampoco se quita sin avisar", !driver.Save() && Exists("Primera") && window.PendingCount == 1);
            SetValue("Primera", "MUIVerb", "Primera C");
            Check("Si vuelve a estar igual, no pregunta", driver.Save() && !Exists("Primera") && driver.Question == null);
            AddCommand("Primera");
            var removed = RemovedEntryStore.Load().First(entry => entry.Name == "Primera C");
            Check("No se recupera encima de otra nueva", !(bool)driver.Call("RecoverEntry", removed) && window.StatusText.Contains("Ya hay otra") && window.PendingCount == 0);
            Registry.CurrentUser.DeleteSubKeyTree(Files + "Primera");
            Recover(driver, removed);
            Check("Y sin ella, sí", driver.Save() && ReadName("Primera") == "Primera C");
            driver.Remove("Primera C");
            driver.Save();
        }

        private static void Recover(WindowDriver driver, RemovedMenuEntry entry)
        {
            if (!(bool)driver.Call("RecoverEntry", entry)) throw new InvalidOperationException(driver.Window.StatusText);
            driver.Show();
        }

        /// <summary>Al salir del menú se pregunta, y cada uno tiene su historial.</summary>
        private static void RunQuestions(WindowDriver driver)
        {
            var window = driver.Window;
            using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Directory\shell\Carpeta\command")) key.SetValue("", "notepad.exe \"%1\"");
            using (var key = Registry.CurrentUser.CreateSubKey(Shared + @"Todo\command")) key.SetValue("", "notepad.exe \"%1\"");
            using (var key = Registry.CurrentUser.CreateSubKey(Texts + @"ShellEd_1\command")) key.SetValue("", "notepad.exe \"%1\"");
            using (var key = Registry.CurrentUser.CreateSubKey(Texts + "ShellEd_1")) { key.SetValue("MUIVerb", "Texto"); key.SetValue("ShellEdOwned", 1); }
            driver.Call("ReloadMenus");
            void GoTo(MenuEditorMode mode)
            {
                driver.Call("SetContextTarget", mode, false, false);
                driver.Show();
            }

            driver.Rename("Segunda C", "Segunda D");
            driver.Answer = MessageBoxResult.Cancel;
            GoTo(MenuEditorMode.Folder);
            Check("Al cambiar de sitio pregunta, y «Cancelar» se queda", driver.Question.Contains("un cambio sin guardar") && driver.Names().Contains("Segunda D"));
            driver.Answer = MessageBoxResult.No;
            GoTo(MenuEditorMode.Folder);
            Check("«Deshacer cambios» vuelve a lo guardado y sigue", driver.Names().Contains("Carpeta") && window.PendingCount == 0 && !window.HasHistory && ReadName("Segunda") == "Segunda C");
            driver.Answer = null;
            driver.Rename("Carpeta", "Carpeta B");
            driver.Answer = MessageBoxResult.Yes;
            GoTo(MenuEditorMode.File);
            Check("«Guardar» guarda y sigue", RegistryMenuEntry.Load(MenuEditorMode.Folder).Any(entry => entry.Name == "Carpeta B") && driver.Names().Contains("Segunda C"));
            driver.Answer = null;
            Check("Lo deshecho al salir se puede rehacer al volver", window.CanRedo && !window.CanUndo);
            driver.Redo();
            Check("Cada menú tiene su historial", driver.Names().Contains("Segunda D") && driver.Save());
            GoTo(MenuEditorMode.Folder);
            Check("El de la carpeta se vació al guardarla", !window.HasHistory && driver.Names().Contains("Carpeta B"));

            GoTo(MenuEditorMode.File);
            driver.Rename("Todo", "Todo A");
            driver.Undo();
            GoTo(MenuEditorMode.Folder);
            driver.Rename("Todo", "Todo B");
            driver.Save();
            GoTo(MenuEditorMode.File);
            Check("Una entrada de los dos menús cambia en los dos, y lo que el otro podía rehacer ya no vale", driver.Names().Contains("Todo B") && !window.HasHistory);

            driver.Call("SwitchSpecificEntries", RegistryMenuEntry.ExtensionScopePrefix + @".txt\shell");
            driver.Show();
            driver.Rename("Texto", "Texto B");
            driver.Save();
            driver.Remove("Texto B");
            driver.Undo();
            driver.Call("SwitchSpecificEntries", (string)null);
            driver.Show();
            Check("Al dejar la extensión no se da por quitado nada", window.PendingCount == 0 && !window.HasHistory && !driver.Names().Contains("Texto"));
            driver.Call("SwitchSpecificEntries", RegistryMenuEntry.ExtensionScopePrefix + @".txt\shell");
            driver.Show();
            driver.Redo();
            Check("Al volver sigue su historial", !driver.Names().Contains("Texto") && driver.Save() && ReadValue(Texts + "ShellEd_1", "MUIVerb") == null);
            driver.Call("SwitchSpecificEntries", (string)null);
            driver.Show();

            driver.Rename("Tercera", "Tercera B");
            driver.Call("SetExtendedPreview", true);
            driver.Call("SetExtendedPreview", false);
            Check("Ver el menú extendido no pregunta", window.PendingCount == 1);
            driver.Undo();
            Check("Si nada ha cambiado fuera, refrescar conserva el historial", (bool)driver.Call("IsUpToDate") && window.CanRedo);
            SetValue("Tercera", "Icon", "shell32.dll,-4");
            Check("Y si ha cambiado, se da cuenta", !(bool)driver.Call("IsUpToDate"));
            using (var key = Registry.CurrentUser.OpenSubKey(Files + "Tercera", true)) key.DeleteValue("Icon");
            driver.Redo();
            var menu = (ContextMenu)driver.Call("CreateHistoryMenu");
            var items = menu.Items.OfType<MenuItem>().ToList();
            Check("El desplegable enseña el historial y dónde está", string.Join("|", items.Select(item => (item.Header as TextBlock)?.Text + ":" + item.InputGestureText))
                == "Como está guardado:|Nombre cambiado a «Tercera B»:Ahora|:" && items[^1].IsEnabled);
            items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            driver.Show();
            Check("Y vuelve al punto que se elija", window.PendingCount == 0 && window.CanRedo && driver.Names().Contains("Tercera"));
            driver.ClearHistory();
        }

        /// <summary>Mover a un submenú y fuera de él, y recuperar una entrada quitada.</summary>
        private static void RunMoves(WindowDriver driver)
        {
            var window = driver.Window;
            string before = SubmenuChecks.Dump(Files.TrimEnd('\\'));
            var menu = driver.Find("Menu");
            Check("Se mueve a un submenú, sin tocar el Registro", (bool)driver.Call("MoveEntryTo", driver.Find("Tercera"), menu, null, true) && window.OpenMenu == menu
                && window.SelectedEntry.Name == "Tercera" && window.PendingCount == 1 && driver.History.Texts[^1] == "«Tercera» movido a «Menu»" && SubmenuChecks.Dump(Files.TrimEnd('\\')) == before);
            driver.Undo();
            Check("Deshacer lo devuelve en un solo paso", menu.Children.Count == 3 && window.PendingCount == 0 && !window.CanUndo && window.SelectedEntry?.Name == "Tercera");
            driver.Redo();
            Check("Al guardar queda dentro del menú y no fuera", driver.Save() && Load("Menu").Children.Count == 4 && !Exists("Tercera") && window.PendingCount == 0);
            Check("También se saca de él", (bool)driver.Call("MoveEntryTo", menu.Children.Single(entry => entry.Name == "uno"), null, null, true) && window.OpenMenu == null && driver.Save()
                && Load("Menu").Children.Count == 3 && Loaded().Split(',').Contains("uno"));
            driver.Call("MoveEntryTo", driver.Find("uno"), menu, null, true);
            driver.Call("MoveEntryTo", menu.Children.Single(entry => entry.Name == "Tercera"), null, null, true);
            Check("Y se vuelven a mover los dos a la vez", driver.Save() && Load("Menu").Children.Count == 3 && Loaded().Split(',').Contains("Tercera") && Load("Menu").Children.Any(entry => entry.Name == "uno")
                && !Loaded().Split(',').Contains("uno"));
            RunClassicDrops(driver, menu);
            Check("Un menú no se mete en otro", !(bool)driver.Call("MoveEntryTo", menu, menu, null, true) && !window.CanUndo);
            driver.ClearHistory();

            driver.Remove("Tercera");
            driver.Save();
            var removed = RemovedEntryStore.Load().First(entry => entry.Name == "Tercera");
            driver.ClearHistory();
            Check("Recuperar es un cambio más, sin guardar", (bool)driver.Call("RecoverEntry", removed) && window.PendingCount == 1 && !Loaded().Split(',').Contains("Tercera")
                && driver.History.Texts[^1] == "«Tercera» recuperado");
            Check("No se recupera dos veces", !(bool)driver.Call("RecoverEntry", removed) && window.StatusText.Contains("ya está"));
            driver.Undo();
            Check("Se puede deshacer", window.PendingCount == 0 && driver.Entries.All(entry => entry.Name != "Tercera"));
            driver.Redo();
            Check("Y al guardar vuelve, y su copia desaparece", driver.Save() && Loaded().Split(',').Contains("Tercera") && RemovedEntryStore.Load().All(entry => entry.Id != removed.Id));

            driver.Remove("Menu");
            driver.Save();
            driver.Call("ReloadMenus");
            driver.Show();
            driver.Call("RecoverEntry", RemovedEntryStore.Load().First(entry => entry.Name == "Menu"));
            Check("Tras volver a abrir ShellEd, un menú se recupera con su contenido", driver.Find("Menu").Children.Count == 3 && driver.Save() && Load("Menu").Children.Count == 3
                && window.PendingCount == 0);
        }

        public static void RunModern()
        {
            using var registry = new TestRegistry();
            using var folder = new TestFolder();
            var context = new ModernServiceChecks.Context(folder.Path);
            context.Service.InstallCertificate(null, CancellationToken.None);
            var driver = ModernEditorChecks.CreateDriver(context);
            var window = driver.Window;
            string Titles() => context.Titles();
            string Children(int index) => string.Join(",", context.Storage.Load(out _)[index].Node.Children.Select(child => child.Title));

            driver.AddCommand("A");
            driver.AddCommand("B");
            driver.Call("AddMenu_Click", null, null);
            window.SelectedEntry.Name = "M";
            driver.Open("M");
            driver.AddCommand("uno");
            driver.AddCommand("dos");
            driver.Close();
            Check("Las nuevas se acumulan sin preguntar", window.PendingCount == 5 && Titles() == "");
            driver.Selected = driver.Find("A");
            driver.Call("SetPlacement", ModernPlacement.MainMenu);
            Check("Se guardan juntas y en orden", driver.Save() && Titles() == "1:A,2:B,3:M" && Children(2) == "uno,dos" && !window.HasHistory);

            // Lo que hizo el usuario: quitar dos entradas y un menú y mover la de otra aplicación a «Extensiones».
            const string family = ModernPreviewChecks.Family;
            ModernPreviewChecks.SetPreference("ShowExtensions", 1);
            ModernPreviewChecks.SetPreference(@"extensions\" + family, 1);
            int start = driver.History.Position;
            driver.Remove("A");
            driver.Remove("B");
            driver.Remove("M");
            driver.Selected = new ModernMenuEntry("Notepad", "Editar en el Bloc de notas", "*", "{1}", family);
            driver.Call("SetPlacement", ModernPlacement.Extensions);
            Check("Quitar dos entradas y un menú y mover otra son cuatro cambios", window.PendingCount == 4 && driver.Entries.Count == 0 && Titles() == "1:A,2:B,3:M"
                && ModernMenuPreferences.ReadPlacement(family) == ModernPlacement.MainMenu);
            Check("El historial los cuenta todos", string.Join("|", driver.History.Texts.Skip(start))
                == "«A» quitado|«B» quitado|Menú «M» quitado|«Editar en el Bloc de notas» movido a Extensiones");
            driver.Undo(4);
            Check("Y se deshacen los cuatro", window.PendingCount == 0 && driver.Names() == "A,B,M" && driver.Find("M").Children.Count == 2 && driver.History.Position == start);
            driver.Call("GoToHistory", start + 4);
            driver.Show();
            Check("Se rehacen de una vez y se guardan", window.PendingCount == 4 && driver.Save() && Titles() == "" && context.Registrar.Slots() == ""
                && ModernMenuPreferences.ReadPlacement(family) == ModernPlacement.Extensions && context.Service.LoadRemoved().Count == 3);
            foreach (var copy in context.Service.LoadRemoved().OrderBy(entry => entry.Name).ToList()) Recover(driver, copy);
            Check("Lo quitado se recupera sin guardar", window.PendingCount >= 3 && Titles() == "" && driver.Names() == "A,B,M");
            Check("Vuelve con su contenido y a donde salía", driver.Save() && Titles() == "1:A,2:B,3:M" && Children(2) == "uno,dos" && context.Service.LoadRemoved().Count == 0
                && ModernMenuPreferences.ReadPlacement(ModernPackageBuilder.GetFamilyName(1)) == ModernPlacement.MainMenu
                && ModernMenuPreferences.ReadPlacement(ModernPackageBuilder.GetFamilyName(2)) == ModernPlacement.Extensions && window.PendingCount == 0);

            driver.Open("M");
            driver.Remove("uno");
            Check("Un comando de un submenú se quita al guardar, con copia", Children(2) == "uno,dos" && driver.Save() && Children(2) == "dos"
                && context.Service.LoadRemoved().Single().Scope.Contains("Dentro de «M»"));
            Recover(driver, context.Service.LoadRemoved().Single());
            Check("Y se recupera dentro de él", driver.Save() && Children(2) == "dos,uno" && context.Service.LoadRemoved().Count == 0);
            driver.Remove("uno");
            driver.Close();
            driver.Remove("M");
            driver.Save();
            Recover(driver, context.Service.LoadRemoved().Single());
            Check("Un menú quitado después de su contenido se recupera entero", driver.Save() && Children(2) == "dos,uno" && window.PendingCount == 0);

            // Mover.
            driver.Close();
            driver.Call("MoveEntryTo", driver.Find("A"), driver.Find("M"), null, true);
            Check("Una entrada se mueve a un submenú y libera su hueco", window.PendingCount == 1 && driver.Save() && Titles() == "2:B,3:M" && Children(1) == "dos,uno,A");
            driver.Call("MoveEntryTo", driver.Find("A"), null, driver.Get<System.Collections.ObjectModel.ObservableCollection<MenuEntry>>("modernEntries")[0], false);
            Check("Y se saca de él delante de otra", driver.Save() && Titles() == "1:A,2:B,3:M" && Children(2) == "dos,uno" && window.PendingCount == 0);
            driver.Call("MoveEntryTo", driver.Find("M").Children[1], null, null, true);
            Check("Un comando sale de su submenú", driver.Save() && Titles() == "1:A,2:B,3:M,4:uno" && Children(2) == "dos");
            driver.Remove("uno");
            driver.Save();

            // Recuperar.
            driver.Remove("B");
            driver.Save();
            driver.ReloadModern();
            driver.ClearHistory();
            Check("Recuperar en el moderno es temporal", (bool)driver.Call("RecoverEntry", context.Service.LoadRemoved().First(entry => entry.Name == "B")) && window.PendingCount == 1 && Titles() == "1:A,3:M");
            Check("Y se guarda", driver.Save() && Titles().Contains("B") && context.Service.LoadRemoved().All(entry => entry.Name != "B"));

            // Fallos por partes.
            driver.ClearHistory();
            driver.Rename("A", "A3");
            driver.AddCommand("Falla");
            context.Registrar.FailOn = 4;
            Check("Si falla una parte, las demás se guardan y se dice cuál", !driver.Save() && driver.Error.Contains("Falla") && !driver.Error.Contains("A3") && Titles().StartsWith("1:A3,")
                && window.PendingCount == 1 && driver.Find("Falla").SaveError != null);
            context.Registrar.FailOn = 0;
            Check("Lo que faltaba se guarda después", driver.Save() && Titles().Contains("Falla") && window.PendingCount == 0);
            context.Registrar.FailRemoval = true;
            driver.Remove("Falla");
            driver.Rename("A3", "A4");
            Check("Si Windows no deja quitar una, sigue pendiente de quitar", !driver.Save() && driver.Error.Contains("No se pudo quitar") && Titles().Contains("Falla") && Titles().Contains("A4")
                && window.PendingCount == 1 && driver.Entries.All(entry => entry.Name != "Falla"));
            context.Registrar.FailRemoval = false;
            driver.Undo(2);
            Check("Y se puede deshacer", driver.Names().Contains("Falla") && driver.Save() && Titles().StartsWith("1:A3,") && !window.HasHistory);

            // Otro menú del moderno, que comparte los huecos.
            driver.ClearHistory();
            string files = driver.Names();
            driver.Remove(files.Split(',')[1]);
            driver.Save();
            driver.Call("SetContextTarget", MenuEditorMode.Folder, false, false);
            driver.Show();
            driver.AddCommand("Carpeta");
            driver.Selected = driver.Find("Carpeta");
            Check("Guardar en otro menú no toca lo de este", driver.Save() && Titles().Contains("Carpeta"));
            driver.Call("SetContextTarget", MenuEditorMode.File, false, false);
            Recover(driver, context.Service.LoadRemoved().First());
            Check("Y al volver se recupera sin tocar lo del otro", driver.Save() && driver.Names().Split(",").Order().SequenceEqual(files.Split(",").Order()) && Titles().Contains("Carpeta") && window.PendingCount == 0);

            // Cambios de fuera.
            driver.Rename("A3", "A5");
            string data = context.Storage.ReadText(1);
            context.Storage.WriteText(1, data.Replace("A3", "De otro"));
            Check("Si cambió fuera, no se pisa sin avisar", !driver.Save() && driver.Question.Contains("A5") && context.Storage.ReadText(1).Contains("De otro"));
            context.Storage.WriteText(1, data);
            Check("Si no, no pregunta", driver.Save() && driver.Question == null && Titles().StartsWith("1:A5,"));

            RunFilledMenu(driver, context);
            RunNotices(driver, context);
            RunModernDrops(driver, context);
            RunSlots(driver, context);
            driver.ClearHistory();
        }

        /// <summary>Un menú que se guarda vacío y se llena después: al quitarlo, nada ha cambiado fuera de ShellEd.</summary>
        private static void RunFilledMenu(WindowDriver driver, ModernServiceChecks.Context context = null)
        {
            driver.Close();
            driver.Call("AddMenu_Click", null, null);
            driver.Selected.Name = "Mi menú";
            driver.Save();
            foreach (string name in new[] { "Entrada 3", "Entrada 4" })
            {
                driver.Close();
                driver.Open("Mi menú");
                driver.AddCommand(name);
                driver.Save();
            }
            driver.Remove("Entrada 4");
            driver.Save();
            driver.Close();
            driver.Remove("Mi menú");
            if (context != null)
            {
                var (slot, node) = context.Storage.Load(out _).Single(item => item.Node.Title == "Mi menú");
                string text = context.Storage.ReadText(slot);
                node.Children.Add(new ModernMenuNode { Title = "De otro", Executable = "notepad.exe" });
                context.Storage.WriteText(slot, node.ToJson());
                Check("Si otro programa le ha añadido algo, sí avisa", !driver.Save() && driver.Question.Contains("Mi menú"));
                context.Storage.WriteText(slot, text);
            }
            Check($"Quitar un menú llenado después de guardarlo no avisa de cambios de fuera ({(context != null ? "moderno" : "clásico")})", driver.Save() && driver.Question == null);
        }

        /// <summary>El Explorador se entera de los paquetes que cambian, cuando ya está escrito dónde salen.</summary>
        private static void RunNotices(WindowDriver driver, ModernServiceChecks.Context context)
        {
            driver.Close();
            driver.DescribeWindows = () => string.Join(",", context.Registrar.Packages.Keys.Order().Select(slot =>
                slot + ":" + ModernMenuPreferences.ReadPlacement(ModernPackageBuilder.GetFamilyName(slot))));
            driver.AddCommand("Aviso");
            driver.Call("SetPlacement", ModernPlacement.MainMenu);
            driver.Notices.Clear();
            driver.Save();
            Check("Al añadir una entrada se avisa una vez, con su paquete y su sitio ya guardados",
                driver.Notices.Count == 1 && driver.Notices[0].EndsWith(((OwnModernMenuEntry)driver.Find("Aviso")).Slot + ":MainMenu"));
            driver.Rename("Aviso", "Aviso B");
            driver.Save();
            Check("Cambiar solo el nombre no avisa, porque el componente lo lee cada vez", driver.Notices.Count == 1);
            driver.Selected = driver.Find("Aviso B");
            driver.Call("SetPlacement", ModernPlacement.Extensions);
            driver.Save();
            Check("Cambiar dónde sale avisa", driver.Notices.Count == 2 && driver.Notices[1].EndsWith(":Extensions"));
            driver.Remove("Aviso B");
            driver.Save();
            Check("Quitarla también", driver.Notices.Count == 3 && driver.Notices[2] != driver.Notices[1]);
        }

        private static bool Drop(WindowDriver driver, MenuEntry source, MenuEntry target, DropPosition position, MenuEntry menu = null)
        {
            bool dropped = (bool)driver.Call("DropEntry", new MenuEntryDrop(source, target, menu, position));
            driver.Show();
            return dropped;
        }

        private static void RunClassicDrops(WindowDriver driver, MenuEntry menu)
        {
            var window = driver.Window;
            string before = SubmenuChecks.Dump(Files.TrimEnd('\\')), names = driver.Names();
            string Inside() => string.Join(",", menu.Children.Select(entry => entry.Name));
            string inside = Inside();
            MenuEntry Root(string name) => driver.Entries.Single(entry => entry.Name == name);

            Check("Arrastrar a un submenú lo mete al final", Drop(driver, Root("Tercera"), menu, DropPosition.Inside) && Inside() == inside + ",Tercera" && window.PendingCount == 1
                && driver.History.Texts.Count == 1 && SubmenuChecks.Dump(Files.TrimEnd('\\')) == before);
            driver.Undo();
            driver.Close();
            Check("Deshacer lo saca en un paso", Inside() == inside && driver.Names() == names && window.PendingCount == 0);
            MenuEntry first = menu.Children[0];
            Check("Entre dos elementos del submenú, lo mete ahí", Drop(driver, Root("Tercera"), first, DropPosition.Below, menu) && menu.Children[1].Name == "Tercera");
            driver.Undo();
            driver.Close();
            Check("Un elemento del submenú se saca junto a otro del menú", Drop(driver, first, Root("Tercera"), DropPosition.Above) && window.OpenMenu == null
                && driver.Entries.IndexOf(window.SelectedEntry) == driver.Entries.IndexOf(Root("Tercera")) - 1 && menu.Children.Count == 2);
            driver.Undo();
            driver.Close();
            Check("O soltándolo en el menú, al final", Drop(driver, first, null, DropPosition.Inside) && driver.Entries[^1].Name == first.Name && window.PendingCount == 1);
            driver.Undo();
            driver.Close();
            driver.Call("AddMenu_Click", null, null);
            MenuEntry other = window.SelectedEntry;
            Check("Un menú no entra en otro, ni entre sus elementos", !Drop(driver, other, menu, DropPosition.Inside) && !Drop(driver, other, first, DropPosition.Above, menu)
                && !Drop(driver, other, null, DropPosition.Inside, menu) && menu.Children.Count == 3);
            Check("Pero sí se ordena", Drop(driver, other, driver.Entries[0], DropPosition.Above) && driver.Entries[0] == other);
            driver.Undo(2);
            var windows = new ModernSampleEntry("De Windows");
            Check("Junto a algo de Windows no se suelta", !Drop(driver, Root("Tercera"), windows, DropPosition.Above));
            driver.ClearHistory();
        }

        private static void RunModernDrops(WindowDriver driver, ModernServiceChecks.Context context)
        {
            var window = driver.Window;
            driver.Close();
            string Titles() => context.Titles();
            ModernPreviewChecks.SetPreference("ShowExtensions", 1);
            ModernPreviewChecks.SetPreference(@"extensions\" + ModernPreviewChecks.Family, 1);
            foreach (string name in new[] { "Uno", "Dos" })
            {
                driver.AddCommand(name);
                driver.Call("SetPlacement", ModernPlacement.Extensions);
            }
            driver.Call("AddMenu_Click", null, null);
            window.SelectedEntry.Name = "Grupo";
            driver.Call("SetPlacement", ModernPlacement.MainMenu);
            driver.Save();
            var (uno, dos, grupo) = (driver.Find("Uno"), driver.Find("Dos"), driver.Find("Grupo"));
            ModernPlacement Placement(MenuEntry entry) => ((IModernPlacement)entry).Placement;
            var heading = new ModernPreviewComposer().Compose(Array.Empty<ModernMenuEntry>(), new[] { uno }, MenuEditorMode.File, false, null)
                .Single(entry => entry.Name == ModernPreviewComposer.ExtensionsTitle);
            string saved = Titles();

            Check("Sacar de «Extensiones» cambia dónde sale", Drop(driver, uno, null, DropPosition.Inside) && Placement(uno) == ModernPlacement.MainMenu && window.PendingCount == 1
                && driver.History.Texts[^1] == "«Uno» movido al menú principal" && Titles() == saved);
            Check("Y meterla de nuevo, también", Drop(driver, uno, heading, DropPosition.Inside) && Placement(uno) == ModernPlacement.Extensions && window.PendingCount == 0);
            Check("Donde ya está no se suelta", !Drop(driver, uno, null, DropPosition.Inside, heading));
            driver.ClearHistory();
            Check("Junto a una del menú principal cambia de sitio y de orden, en un paso", Drop(driver, dos, grupo, DropPosition.Below) && Placement(dos) == ModernPlacement.MainMenu
                && driver.Entries.IndexOf(dos) == driver.Entries.IndexOf(grupo) + 1 && driver.History.Texts.Count == 1);
            driver.Undo();
            Check("Deshacerlo devuelve las dos cosas", Placement(dos) == ModernPlacement.Extensions && driver.Entries.IndexOf(dos) < driver.Entries.IndexOf(grupo) && window.PendingCount == 0);
            Drop(driver, uno, grupo, DropPosition.Inside);
            Check("Se mete en un submenú propio", driver.Save() && grupo.Children.Single().Name == "Uno" && !Titles().Contains("Uno"));
            driver.Close();
            Check("Y de él se saca directamente a «Extensiones»", Drop(driver, grupo.Children[0], heading, DropPosition.Inside) && Placement(window.SelectedEntry) == ModernPlacement.Extensions
                && driver.Save() && Titles().Contains("Uno"));
            grupo = driver.Find("Grupo");
            Check("O al menú principal", Drop(driver, driver.Find("Uno"), grupo, DropPosition.Inside) && Drop(driver, grupo.Children[0], grupo, DropPosition.Above)
                && Placement(window.SelectedEntry) == ModernPlacement.MainMenu && driver.Entries.IndexOf(window.SelectedEntry) == driver.Entries.IndexOf(grupo) - 1);
            driver.Save();

            var app = new ModernMenuEntry("Notepad", "Editar en el Bloc de notas", "*", "{1}", ModernPreviewChecks.Family);
            driver.Set("modernPreviewExtensions", new List<ModernMenuEntry> { app });
            driver.Window.PreviewMenuEntries.Refresh();
            Check("La de otra aplicación entra en «Extensiones»", Drop(driver, app, heading, DropPosition.Inside) && Placement(app) == ModernPlacement.Extensions && window.PendingCount == 1
                && ModernMenuPreferences.ReadPlacement(ModernPreviewChecks.Family) == ModernPlacement.MainMenu);
            Check("Pero no en un submenú propio ni para ordenarse", !Drop(driver, app, grupo, DropPosition.Inside) && !Drop(driver, app, driver.Find("Dos"), DropPosition.Below));
            Check("Se aplica al guardar", driver.Save() && ModernMenuPreferences.ReadPlacement(ModernPreviewChecks.Family) == ModernPlacement.Extensions);
        }

        private static void RunSlots(WindowDriver driver, ModernServiceChecks.Context context)
        {
            var window = driver.Window;
            int used = context.Service.GetUsedCount();
            context.Service.Save(context.Service.Load(out _).Concat(Enumerable.Range(0, ModernMenuSlots.Count - used)
                .Select(number => (0, new ModernMenuNode { Title = "R" + number, Executable = "notepad.exe" }))).ToList());
            driver.ReloadModern();
            driver.ClearHistory();
            driver.Show();
            driver.Remove("R0");
            string message = (string)typeof(MainWindow).GetProperty("NoSlotMessage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(window);
            Check("El hueco de una quitada no está libre hasta guardar, y se explica", !window.HasFreeModernSlot && message.Contains("Guarda el menú"));
            driver.Save();
            Check("Al guardar queda libre", window.HasFreeModernSlot);
            driver.AddCommand("Nueva");
            driver.Remove("R1");
            Check("Con el menú lleno se quita antes de añadir", driver.Save() && context.Titles().Contains("Nueva") && context.Service.GetUsedCount() == ModernMenuSlots.Count - 1);
            driver.Remove("R2");
            driver.Save();
            driver.AddCommand("Otra");
            driver.Save();

            driver.Remove("R3");
            driver.Save();
            Recover(driver, context.Service.LoadRemoved().First(entry => entry.Name == "R3"));
            context.Trust.Items.Clear();
            Check("Sin certificado no vuelve, se dice y no se pierde el historial", !driver.Save() && driver.Error.Contains("certificado") && window.PendingCount == 1
                && window.CanUndo && context.Service.LoadRemoved().Any(entry => entry.Name == "R3"));
            context.Service.InstallCertificate(null, CancellationToken.None);
            Check("Con él, se guarda", driver.Save() && context.Titles().Contains("R3") && window.PendingCount == 0);
        }

        private static WindowDriver CreateClassic()
        {
            var driver = new WindowDriver();
            driver.Set("isModernMenu", false);
            driver.Call("SetMode", MenuEditorMode.File);
            driver.Show();
            return driver;
        }

        private static bool Removes(WindowDriver driver, string name)
        {
            driver.Remove(name);
            return true;
        }

        private static string Pending(WindowDriver driver) =>
            string.Join(",", driver.Entries.Where(entry => entry.IsPending).Select(entry => entry.Name).OrderBy(name => name, StringComparer.Ordinal));

        private static MenuEntry Load(string name) => RegistryMenuEntry.Load(MenuEditorMode.File).Single(entry => entry.Name == name);

        private static string Loaded() => string.Join(",", RegistryMenuEntry.Load(MenuEditorMode.File).Select(entry => entry.Name));

        /// <summary>Sin lo que ShellEd añade al guardar: el orden de «shell» y la referencia de un menú a su contenido.</summary>
        private static string WithoutOrder(string dump) => System.Text.RegularExpressions.Regex.Replace(dump, @"(?<=^|[{|:;])(ExtendedSubCommandsKey)?=String:[^{;]*;?", "");

        private static bool Exists(string path)
        {
            using var key = Registry.CurrentUser.OpenSubKey(Files + path);
            return key != null;
        }

        private static string ReadName(string path) => ReadValue(Files + path, "MUIVerb") as string;

        private static object ReadValue(string path, string name)
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            return key?.GetValue(name);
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
