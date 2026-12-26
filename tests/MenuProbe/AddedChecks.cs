using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Lista «Añadido con ShellEd».</summary>
    internal static class AddedChecks
    {
        private const string Classes = @"Software\Classes\";
        private static readonly CopyDestination Files = new("", false, MenuEditorMode.File);
        private static readonly CopyDestination Folders = new("", false, MenuEditorMode.Folder);
        private static readonly CopyDestination Desktop = new("", false, MenuEditorMode.Background, true);
        private static readonly CopyDestination Json = new("", false, MenuEditorMode.File, false, ".json");

        public static void Run()
        {
            using var registry = new TestRegistry();
            using var folder = new TestFolder();
            var context = new ModernServiceChecks.Context(folder.Path);
            context.Service.InstallCertificate(null, CancellationToken.None);
            var driver = ModernEditorChecks.CreateDriver(context);
            var window = driver.Window;
            var log = new AddedEntryLog(context.Service);
            string asked = null;
            bool accepts = true;
            driver.Set("confirmRemoval", (Func<Window, string, bool>)((owner, text) =>
            {
                asked = text;
                return accepts;
            }));
            AddedEntry Find(string name, bool isModern = false) => log.Load().SingleOrDefault(entry => entry.Name == name && entry.IsModern == isModern);
            string List() => string.Join(",", log.Load().Select(entry => (entry.IsModern ? "m:" : "c:") + entry.Name + (entry.State == AddedEntryState.Present ? "" : "(" + entry.State + ")")).Order());
            bool RemoveAll(params AddedEntry[] entries)
            {
                bool removed = (bool)driver.Call("RemoveAdded", window, (IReadOnlyList<AddedEntry>)entries);
                driver.Show();
                return removed;
            }

            using (var key = Registry.CurrentUser.CreateSubKey(Classes + @"*\shell\Ajeno"))
            {
                key.SetValue("MUIVerb", "Ajeno");
                key.SetValue("ExtendedSubCommandsKey", @"*\shell\Ajeno\ExtendedSubCommandsKey");
                using var child = key.CreateSubKey(@"ExtendedSubCommandsKey\Shell\suyo\command");
                child.SetValue("", "notepad.exe");
            }
            using (var key = Registry.CurrentUser.CreateSubKey(Classes + @"Directory\shell\ShellEd_antigua"))
            {
                key.SetValue("", "Sin marca");
                using var command = key.CreateSubKey("command");
                command.SetValue("", "notepad.exe");
            }
            driver.Call("ReloadMenus");

            foreach (bool isModern in new[] { false, true })
            {
                Go(driver, Files with { IsModern = isModern });
                driver.AddCommand("General");
                driver.Save();
                Go(driver, Json with { IsModern = isModern });
                driver.Call("AddMenu_Click", null, null);
                driver.Selected.Name = "MenuJson";
                driver.Show();
                driver.Open("MenuJson");
                driver.AddCommand("uno");
                driver.AddCommand("dos");
                driver.Close();
                driver.Save();
                Go(driver, Desktop with { IsModern = isModern });
                driver.AddCommand("Escritorio");
                driver.Save();
            }
            Go(driver, Files);
            driver.Open("Ajeno");
            driver.AddCommand("En ajeno");
            driver.Close();
            driver.Save();
            Check("Reúne lo de todos los menús, y del ajeno solo lo añadido",
                List() == "c:En ajeno,c:Escritorio,c:General,c:MenuJson,c:Sin marca(Doubtful),m:Escritorio,m:General,m:MenuJson");
            Check("Con sitio, extensión y contenido", Find("MenuJson") is { Extensions: ".json", Place: "Archivos .json", Content: "Menú con 2 elementos", MenuType: "Clásico" }
                && Find("MenuJson", true) is { Extensions: ".json", Place: "Archivos .json", Content: "Menú con 2 elementos", MenuType: "Moderno" }
                && Find("En ajeno").Place == "Todos los archivos · Dentro de «Ajeno»" && Find("Escritorio").Place == "Solo el Escritorio" && Find("General").Content.Contains("notepad.exe"));
            Check("Y fecha, salvo en lo dudoso", log.Load().All(entry => entry.State == AddedEntryState.Doubtful ? entry.Created == null
                : DateTime.UtcNow - entry.Created is { TotalMinutes: >= 0 and < 5 }));

            // El registro sigue los cambios hechos aquí.
            foreach (bool isModern in new[] { false, true })
            {
                string type = isModern ? "Moderno: " : "Clásico: ";
                Go(driver, Json with { IsModern = isModern });
                DateTime? created = Find("General", isModern).Created;
                driver.Rename("General", "Otra");
                driver.Save();
                driver.Selected = driver.Find("Otra");
                driver.Call("SetScope", ".json");
                driver.Save();
                Check(type + "renombrar y cambiar de ámbito no dejan restos y conservan la fecha", Find("General", isModern) == null && Find("Otra", isModern) is { Extensions: ".json" } other && other.Created == created);
                driver.Call("MoveEntryTo", driver.Find("Otra"), driver.Find("MenuJson"));
                driver.Save();
                Check(type + "al meterla en un menú cuenta como parte de él", Find("Otra", isModern) == null && Find("MenuJson", isModern).Content == "Menú con 3 elementos");
                driver.Show();
                driver.Call("MoveEntryTo", driver.Find("Otra"), null);
                driver.Show();
                driver.Save();
                Check(type + "y al sacarla vuelve con su fecha", Find("Otra", isModern)?.Created == created);
                driver.Call("CloseSubmenu");
                driver.Show();
                driver.Selected = driver.Find("Otra");
                Thread.Sleep(20);
                driver.Call(isModern ? "DuplicateModernEntry" : "DuplicateSelectedEntry", isModern ? new object[] { driver.Selected } : Array.Empty<object>());
                driver.Show();
                driver.Save();
                Check(type + "una copia es otra, con su fecha", Find("Otra - copia", isModern).Created > created);
                driver.Remove("Otra - copia");
                driver.Remove("Otra");
                driver.Save();
                Check(type + "lo quitado deja de estar", Find("Otra", isModern) == null && Find("Otra - copia", isModern) == null);
                driver.Call("RecoverEntry", RemovedEntryStore.Load().Concat(context.Service.LoadRemoved()).First(entry => entry.Name == "Otra" && entry.IsModern == isModern));
                driver.Show();
                driver.Save();
                Check(type + "y lo recuperado vuelve con su fecha", Find("Otra", isModern)?.Created == created);
            }

            // Lo que cambia fuera de ShellEd.
            Registry.CurrentUser.DeleteSubKeyTree(Classes + Find("Otra").Path);
            context.Registrar.Packages.Remove(Find("Otra", true).Slot);
            context.Storage.WriteText(Find("Escritorio", true).Slot, null);
            Check("Detecta lo borrado y lo desinstalado sin ShellEd", Find("Otra").State == AddedEntryState.Missing && Find("Otra", true).State == AddedEntryState.NoPackage
                && Find("Escritorio", true).State == AddedEntryState.Missing);
            driver.Call("ReloadMenus");
            Go(driver, Files);
            driver.AddCommand("Nueva");
            driver.Save();
            Check("Y no lo olvida al guardar otra cosa", Find("Otra")?.State == AddedEntryState.Missing && Find("Nueva") != null);

            // Ir a la entrada.
            Go(driver, Folders);
            Check("Va al menú y la elige", GoTo("MenuJson", true) && window.IsModernMenu && driver.Selected.Name == "MenuJson" && window.SelectedEntryScope == "Se aplica a: Archivos .json");
            Check("También dentro de un menú ajeno", GoTo("En ajeno", false) && window.IsClassicMenu && window.OpenMenu.Name == "Ajeno" && driver.Selected.Name == "En ajeno");
            Check("Y a lo dudoso", GoTo("Sin marca", false) && driver.Selected.Name == "Sin marca");
            bool GoTo(string name, bool isModern)
            {
                bool found = (bool)driver.Call("GoToAdded", Find(name, isModern));
                driver.Show();
                return found;
            }

            CheckDialog(log);

            // Quitar.
            string before = List();
            driver.AddCommand("Pendiente");
            accepts = false;
            Check("Si no se confirma no pasa nada", !RemoveAll(Find("MenuJson")) && List() == before && window.PendingCount == 1);
            Check("La confirmación las nombra y explica qué pasa", asked.Contains("• «MenuJson» (clásico, Archivos .json)") && asked.Contains("al momento") && asked.Contains("«Entradas quitadas»") && asked.Contains("cambios sin guardar"));
            accepts = true;
            driver.Answer = MessageBoxResult.Cancel;
            Check("Ni si se cancela la pregunta de los cambios", !RemoveAll(Find("MenuJson")) && List() == before && window.PendingCount == 1);
            driver.Answer = MessageBoxResult.No;
            int notices = driver.Notices.Count;
            Check("Quita varias de menús distintos y conserva copia", RemoveAll(Find("MenuJson"), Find("MenuJson", true), Find("Otra", true), Find("Otra")) && driver.Error == null
                && List() == "c:En ajeno,c:Escritorio,c:Nueva,c:Sin marca(Doubtful),m:Escritorio(Missing)" && asked.Contains("Esta ya no existe")
                && RemovedEntryStore.Load()[0].Name == "MenuJson" && context.Service.LoadRemoved().Any(entry => entry.Name == "MenuJson") && window.PendingCount == 0
                && driver.Notices.Count == notices + 1 && driver.History.Texts.Count == 0);
            RemovedMenuEntry copy = RemovedEntryStore.Load()[0];
            Check("Y se recupera con su contenido", (bool)driver.Call("RecoverEntry", copy) && driver.Save() && Find("MenuJson").Content == "Menú con 2 elementos");
            RemoveAll(Find("En ajeno"));
            Check("Del menú ajeno solo se quita lo añadido", Find("En ajeno") == null && Registry.CurrentUser.OpenSubKey(Classes + @"*\shell\Ajeno\ExtendedSubCommandsKey\Shell\suyo") != null);
            AddedEntry stale = Find("Nueva");
            Registry.CurrentUser.DeleteSubKeyTree(Classes + stale.Path);
            RemoveAll(stale);
            Check("Si ha desaparecido entretanto, se dice", driver.Error?.Contains("Nueva") == true);
            RemoveAll(Find("Sin marca"));
            Check("Lo dudoso avisa de que puede ser de otro", asked.Contains("podría ser de otro programa") && Find("Sin marca") == null && RemovedEntryStore.Load()[0].Name == "Sin marca");
        }

        private static void CheckDialog(AddedEntryLog log)
        {
            var dialog = new AddedEntriesDialog(log.Load, (owner, entries) => false, false);
            var list = (DataGrid)dialog.FindName("Entries");
            string Names() => string.Join(",", list.Items.Cast<AddedEntry>().Select(entry => entry.Name));
            bool IsEnabled(string button) => ((Button)dialog.FindName(button)).IsEnabled;
            string Text() => ((TextBlock)dialog.FindName("Message")).Text;
            void Choose(params AddedEntryState[] states)
            {
                list.SelectedItems.Clear();
                foreach (AddedEntryState state in states) list.SelectedItems.Add(list.Items.Cast<AddedEntry>().First(entry => entry.State == state && !list.SelectedItems.Contains(entry)));
            }

            Check("Lo dudoso va aparte, al final", Names().EndsWith(",Sin marca") && list.Items.Groups.Count == 2 && !IsEnabled("GoButton") && !IsEnabled("RemoveButton"));
            Choose(AddedEntryState.Present);
            Check("Con una se puede ir o quitar", IsEnabled("GoButton") && IsEnabled("RemoveButton"));
            Choose(AddedEntryState.Present, AddedEntryState.Present);
            Check("Con varias, solo quitar", !IsEnabled("GoButton") && IsEnabled("RemoveButton"));
            Choose(AddedEntryState.Missing);
            Check("A lo que ya no existe no se puede ir", !IsEnabled("GoButton") && IsEnabled("RemoveButton") && Text().Contains("sin ShellEd"));
            Choose(AddedEntryState.Doubtful);
            Check("Lo dudoso se puede quitar solo", IsEnabled("GoButton") && IsEnabled("RemoveButton"));
            Choose(AddedEntryState.Doubtful, AddedEntryState.Present);
            Check("Pero no con otras", !IsEnabled("RemoveButton") && Text().Contains("uno en uno"));
            ((TextBox)dialog.FindName("Search")).Text = "json moderno";
            Check("La búsqueda mira todas las columnas", list.Items.Count > 0 && list.Items.Cast<AddedEntry>().All(entry => entry.IsModern && entry.Extensions == ".json"));
            ((TextBox)dialog.FindName("Search")).Text = "nada de esto";
            Check("Y avisa si no hay nada", list.Items.Count == 0 && ((TextBlock)dialog.FindName("EmptyMessage")).Visibility == Visibility.Visible);
        }

        private static void Go(WindowDriver driver, CopyDestination destination)
        {
            driver.Call("OpenDestination", destination);
            driver.Show();
        }
    }
}
