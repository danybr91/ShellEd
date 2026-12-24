using Microsoft.Win32;
using System;
using System.Linq;
using System.Threading;
using System.Windows.Controls;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Recuperar lo quitado en su menú o en el que está abierto.</summary>
    internal static class RecoverChecks
    {
        private static readonly CopyDestination Files = new("", false, MenuEditorMode.File);
        private static readonly CopyDestination Folders = new("", false, MenuEditorMode.Folder);
        private static readonly CopyDestination Background = new("", false, MenuEditorMode.Background);
        private static readonly CopyDestination Json = new("", false, MenuEditorMode.File, false, ".json");

        public static void Run()
        {
            using var registry = new TestRegistry();
            using var folder = new TestFolder();
            var context = new ModernServiceChecks.Context(folder.Path);
            context.Service.InstallCertificate(null, CancellationToken.None);
            var driver = ModernEditorChecks.CreateDriver(context);
            var window = driver.Window;

            // Un comando y un menú de cada tipo, quitados de todos los archivos.
            foreach (bool isModern in new[] { false, true })
            {
                Go(driver, Files with { IsModern = isModern });
                driver.AddCommand("Suelta");
                driver.Selected.Parameters = "\"%1\"";
                driver.Call("AddMenu_Click", null, null);
                driver.Selected.Name = "Menu";
                driver.Show();
                driver.Open("Menu");
                driver.AddCommand("uno");
                driver.AddCommand("dos");
                driver.Close();
                if (!isModern) driver.AddCommand("Lote", "C:\\Pruebas\\lote.cmd");
                driver.Save();
                driver.Open("Menu");
                driver.Remove("dos");
                driver.Save();
                driver.Close();
                foreach (string name in isModern ? new[] { "Suelta", "Menu" } : new[] { "Suelta", "Menu", "Lote" }) driver.Remove(name);
                Check((isModern ? "Moderno" : "Clásico") + ": quitado", driver.Save() && driver.Names() == "");
            }
            RemovedMenuEntry Removed(string name, bool isModern) => RemovedEntryStore.Load().Concat(context.Service.LoadRemoved()).FirstOrDefault(entry => entry.Name == name && entry.IsModern == isModern);
            Check("La lista dice de qué menú y sitio era", Removed("Suelta", false) is { MenuType: "Clásico", Scope: "Todos los archivos" } && Removed("Menu", true) is { MenuType: "Moderno", Scope: "Todos los archivos" }
                && Removed("dos", true).Scope == "Todos los archivos · Dentro de «Menu»" && Removed("dos", false).Scope == "Todos los archivos · Dentro de «un menú quitado»");

            // En otro sitio del mismo tipo, con algo pendiente.
            foreach (bool isModern in new[] { false, true })
            {
                string type = isModern ? "Moderno: " : "Clásico: ";
                Go(driver, Folders with { IsModern = isModern });
                driver.AddCommand("Otra");
                Check(type + "se añade al menú abierto sin preguntar ni salir de él", Here(driver, Removed("Menu", isModern)) && driver.Names() == "Otra,Menu" && window.PendingCount == 3
                    && window.SelectedEntryScope == "Se aplica a: Carpetas" && window.SelectedEntry.Children.Single().Name == "uno");
                driver.Undo();
                Check(type + "se deshace, y la copia sigue", driver.Names() == "Otra" && Removed("Menu", isModern) != null);
                driver.Redo();
                Check(type + "al guardar deja de estar en «Entradas quitadas»", driver.Save() && driver.Names() == "Otra,Menu" && Removed("Menu", isModern) == null && window.PendingCount == 0);
                driver.Open("Menu");
                Check(type + "un comando entra en el submenú abierto", Here(driver, Removed("Suelta", isModern)) && driver.Names() == "uno,Suelta");
                driver.Call("DiscardPendingChanges");
                driver.Show();
                Check(type + "si se descarta, su copia sigue", Removed("Suelta", isModern) != null && driver.Save());
                driver.Close();
            }

            // De un tipo a otro.
            Go(driver, Json with { IsModern = true });
            Check("Una del clásico se recupera en el moderno, para la extensión que se ve", Here(driver, Removed("Suelta", false)) && window.SelectedEntry is OwnModernMenuEntry && window.IsForExtension);
            Check("Y su copia del clásico se conserva si no era igual", driver.Save() && Removed("Suelta", false) != null);
            Go(driver, Json);
            Check("Y al revés", Here(driver, Removed("Suelta", true)) && window.SelectedEntry is RegistryMenuEntry && window.IsForExtension && driver.Save());

            // Lo que no se admite, con su motivo.
            Go(driver, Files with { IsModern = true });
            Check("Un .cmd no se recupera en el moderno", !Here(driver, Removed("Lote", false)) && window.StatusText.Contains(".cmd") && window.PendingCount == 0);
            Go(driver, Background);
            Check("Ni %1 en un fondo del clásico", !Here(driver, Removed("Suelta", false)) && window.StatusText.Contains("%1"));
            Go(driver, Folders);
            driver.Remove("Menu");
            driver.Save();
            driver.Call("AddMenu_Click", null, null);
            driver.Selected.Name = "Abierto";
            driver.Show();
            driver.Open("Abierto");
            Check("Ni un menú dentro de otro", !Here(driver, Removed("Menu", false)) && window.StatusText.Contains("«Abierto»"));
            CheckDialog(driver, context, Removed("Menu", false), Removed("Suelta", false));

            driver.Close();
            driver.Answer = System.Windows.MessageBoxResult.Cancel;
            Check("En su menú original pregunta si hay cambios en otro, y cancelar no hace nada", !(bool)driver.Call("RecoverEntry", Removed("Suelta", false)) && driver.Question != null && window.PendingCount == 1);
            driver.Answer = System.Windows.MessageBoxResult.No;
            Check("Y si no, va a su menú", (bool)driver.Call("RecoverEntry", Removed("Suelta", false)) && window.SelectedEntryScope == "Se aplica a: Todos los archivos");
            driver.Show();
            Check("Y su copia sobra al guardar", driver.Save() && Removed("Suelta", false) == null);
        }

        private static void CheckDialog(WindowDriver driver, ModernServiceChecks.Context context, RemovedMenuEntry menu, RemovedMenuEntry command)
        {
            var dialog = new RemovedEntriesDialog(context.Service, (string)driver.Call("DescribeCurrentMenu"),
                removed => (((MenuEntryCopy, string))driver.Call("PrepareRecovery", removed)).Item2, removed => (string)driver.Call("GetDeletionBlock", removed), (owner, copies) => false);
            var list = (DataGrid)dialog.FindName("Entries");
            string Text() => ((TextBlock)dialog.FindName("Message")).Text;
            bool IsEnabled(string button) => ((Button)dialog.FindName(button)).IsEnabled;
            Check("El cuadro dice cuál es el menú actual", Text() == "Menú actual: Clásico · Carpetas · Dentro de «Abierto»." && !IsEnabled("RestoreButton") && !IsEnabled("RestoreHereButton"));
            list.SelectedItem = list.Items.Cast<RemovedMenuEntry>().Single(entry => entry.Id == menu.Id);
            Check("Explica por qué no se puede y deja la otra opción", Text().Contains("no puede estar dentro de otro") && IsEnabled("RestoreButton") && !IsEnabled("RestoreHereButton"));
            list.SelectedItem = list.Items.Cast<RemovedMenuEntry>().Single(entry => entry.Id == command.Id);
            Check("Y si se puede, las dos", !Text().Contains("No se puede") && IsEnabled("RestoreButton") && IsEnabled("RestoreHereButton"));
        }

        private static bool Here(WindowDriver driver, RemovedMenuEntry removed)
        {
            bool recovered = (bool)driver.Call("RecoverHere", removed);
            driver.Show();
            return recovered;
        }

        private static void Go(WindowDriver driver, CopyDestination destination)
        {
            driver.Call("OpenDestination", destination);
            driver.Show();
        }
    }
}
