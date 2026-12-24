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
    /// <summary>Eliminar para siempre copias de «Entradas quitadas».</summary>
    internal static class DeleteChecks
    {
        private const string Store = @"Software\ShellEd\Removed\";
        private static readonly CopyDestination Files = new("", false, MenuEditorMode.File);

        public static void Run()
        {
            using var registry = new TestRegistry();
            using var folder = new TestFolder();
            var context = new ModernServiceChecks.Context(folder.Path);
            context.Service.InstallCertificate(null, CancellationToken.None);
            var driver = ModernEditorChecks.CreateDriver(context);
            var window = driver.Window;
            string asked = null;
            bool accepts = true;
            driver.Set("confirmDeletion", (Func<Window, string, bool>)((owner, text) =>
            {
                asked = text;
                return accepts;
            }));
            List<RemovedMenuEntry> Copies() => RemovedEntryStore.Load().Concat(context.Service.LoadRemoved()).ToList();
            RemovedMenuEntry Copy(string name, bool isModern) => Copies().FirstOrDefault(entry => entry.Name == name && entry.IsModern == isModern);
            bool Delete(params RemovedMenuEntry[] copies)
            {
                asked = null;
                return (bool)driver.Call("DeleteRemovedCopies", window, (IReadOnlyList<RemovedMenuEntry>)copies);
            }
            string Block(RemovedMenuEntry copy) => (string)driver.Call("GetDeletionBlock", copy);

            foreach (bool isModern in new[] { false, true })
            {
                string type = isModern ? "Moderno: " : "Clásico: ";
                Go(driver, Files with { IsModern = isModern });
                foreach (string name in new[] { "Queda", "Suelta" }) driver.AddCommand(name);
                driver.Call("AddMenu_Click", null, null);
                driver.Selected.Name = "Menu";
                driver.Show();
                driver.Open("Menu");
                foreach (string name in new[] { "uno", "dos" }) driver.AddCommand(name);
                driver.Close();
                driver.Save();
                driver.Remove("Suelta");
                driver.Save();
                // Otra copia de la misma entrada.
                driver.Call("RecoverEntry", Copy("Suelta", isModern));
                driver.Show();
                driver.Save();
                driver.Selected = driver.Find("Suelta");
                driver.Call(isModern ? "DuplicateModernEntry" : "DuplicateSelectedEntry", isModern ? new object[] { driver.Selected } : Array.Empty<object>());
                driver.Selected.Name = "Suelta";
                driver.Show();
                driver.Save();
                foreach (MenuEntry entry in driver.Entries.Where(entry => entry.Name == "Suelta").ToList())
                {
                    driver.Selected = entry;
                    driver.Call("Remove_Click", null, null);
                }
                driver.Show();
                driver.Save();
                string menus = Menus(context), names = driver.Names();
                List<RemovedMenuEntry> same = Copies().Where(entry => entry.Name == "Suelta" && entry.IsModern == isModern).ToList();
                accepts = false;
                Check(type + "sin confirmar no se elimina nada", same.Count == 2 && !Delete(same[0]) && Copies().Count(entry => entry.IsModern == isModern) == 2
                    && asked.Contains("• «Suelta» (" + (isModern ? "moderno" : "clásico") + ", Todos los archivos, quitada el ") && asked.Contains("no se podrán recuperar"));
                accepts = true;
                Check(type + "de dos copias iguales solo se elimina la elegida", Delete(same[0]) && Copies().Count(entry => entry.IsModern == isModern) == 1 && Copy("Suelta", isModern).Id == same[1].Id);
                Check(type + "los menús y el borrador siguen igual", Menus(context) == menus && driver.Names() == names && window.PendingCount == 0);

                // Recuperada en su menú, sin guardar.
                driver.Call("RecoverEntry", Copy("Suelta", isModern));
                driver.Show();
                Check(type + "no se elimina la que se ha recuperado sin guardar", Block(Copy("Suelta", isModern)).Contains("sin guardar") && !Delete(Copy("Suelta", isModern)) && asked == null && Copy("Suelta", isModern) != null);
                driver.Undo();
                Check(type + "si se deshace, sí, y rehacer ya no la devuelve", Block(Copy("Suelta", isModern)) == null && Delete(Copy("Suelta", isModern)) && Copy("Suelta", isModern) == null
                    && !window.CanRedo && window.PendingCount == 0 && driver.Names() == names);

                // Menú con contenido, y un comando que se quitó antes de él.
                driver.Open("Menu");
                driver.Remove("dos");
                driver.Close();
                driver.Save();
                driver.Remove("Menu");
                driver.Save();
                Go(driver, Files with { IsModern = isModern, Mode = MenuEditorMode.Folder });
                driver.Call("RecoverHere", Copy("Menu", isModern));
                driver.Show();
                Check(type + "tampoco si se ha recuperado en otro menú", Block(Copy("Menu", isModern)) != null);
                driver.Call("DiscardPendingChanges");
                driver.Show();
                Check(type + "un menú se elimina con su contenido y se dice", Delete(Copy("Menu", isModern)) && asked.Contains("menú con un elemento") && Copy("Menu", isModern) == null
                    && Copy("dos", isModern) != null && asked.Contains("«dos»") == !isModern && !window.CanRedo);
                Check(type + "y el comando que era suyo se recupera en el menú actual", (bool)driver.Call("RecoverHere", Copy("dos", isModern)) && driver.Save() && driver.Names() == "dos" && Copy("dos", isModern) == null);
                driver.Remove("dos");
                driver.Save();
            }

            // El registro de «Añadido con ShellEd» no lo toma por borrado fuera.
            RemovedMenuEntry classic = Copy("dos", false), modern = Copy("dos", true);
            using (var settings = Registry.CurrentUser.CreateSubKey(@"Software\ShellEd"))
            {
                string log = (string)settings.GetValue("Added");
                string Item(string identity) => "{\"Identity\":\"" + identity.Replace(@"\", @"\\") + "\",\"Name\":\"dos\",\"IsModern\":false}";
                settings.SetValue("Added", log.TrimEnd(']') + (log == "[]" ? "" : ",") + Item(classic.Path.ToLowerInvariant()) + "," + Item(AddedEntry.GetIdentity(context.Service.ReadRemoved(modern.Id))) + "]");
            }
            Check("Varias a la vez, de los dos tipos", Delete(classic, modern) && asked.Contains("estas 2 copias") && Copies().Count == 0);
            Check("No aparecen como borradas sin ShellEd", string.Join(",", new AddedEntryLog(context.Service).Load().Select(entry => entry.Name + entry.State)) == "QuedaPresent,QuedaPresent");

            // Dañadas, ocultas para este usuario y en uso.
            Directory.CreateDirectory(context.Storage.Removed);
            string path = Path.Combine(context.Storage.Removed, "rota.json"), healthy = Path.Combine(context.Storage.Removed, "sana.json");
            File.WriteAllText(path, "{ dañado");
            File.WriteAllText(healthy, new ModernMenuNode { Title = "Sana", Executable = "notepad.exe" }.ToJson());
            using (var key = Registry.CurrentUser.CreateSubKey(Store + "sinruta")) key.SetValue("Name", "Sin ruta");
            using (var key = Registry.CurrentUser.CreateSubKey(Store + "sindatos")) { key.SetValue("Name", "Sin datos"); key.SetValue("Path", @"*\shell\x"); }
            using (var key = Registry.CurrentUser.CreateSubKey(Store + "oculta")) { key.SetValue("Name", "Oculta"); key.SetValue("Path", @"*\shell\y"); key.SetValue("Disabled", 1); }
            Check("Las copias dañadas salen en la lista", Copies().Count == 5 && Copies().Count(entry => entry.IsDamaged && entry.Scope == "Copia dañada") == 3);
            Check("Y no estorban a «Añadido con ShellEd»", new AddedEntryLog(context.Service).Load().Count == 2);
            Check("Lo que solo está oculto para este usuario no se elimina", Block(Copy("Oculta", false)).Contains("todo el equipo") && !Delete(Copy("Oculta", false)) && Copy("Oculta", false) != null);

            var dialog = new RemovedEntriesDialog(context.Service, "x", entry => null, Block, (owner, copies) => Delete(copies.ToArray()));
            var list = (DataGrid)dialog.FindName("Entries");
            string Enabled() => string.Join(",", new[] { "RestoreHereButton", "RestoreButton", "DeleteButton" }.Where(name => ((Button)dialog.FindName(name)).IsEnabled));
            void Choose(params string[] names)
            {
                list.SelectedItems.Clear();
                foreach (string name in names) list.SelectedItems.Add(list.Items.Cast<RemovedMenuEntry>().First(entry => entry.Name == name));
            }
            Check("Sin elegir nada no se puede hacer nada", Enabled() == "");
            Choose("Sana");
            Check("Una sana se recupera o se elimina", Enabled() == "RestoreHereButton,RestoreButton,DeleteButton");
            Choose("Sin datos");
            Check("Una dañada solo se elimina", Enabled() == "DeleteButton" && ((TextBlock)dialog.FindName("Message")).Text.Contains("no se puede leer"));
            Choose("Sin datos", "Sana");
            Check("Varias solo se eliminan", Enabled() == "DeleteButton");
            Choose("Sana", "Oculta");
            Check("Y si una no se puede, se explica", Enabled() == "" && ((TextBlock)dialog.FindName("Message")).Text.Contains("«Oculta»"));
            Choose("Sin nombre", "Sin datos", "Sin ruta");
            dialog.GetType().GetMethod("Delete_Click", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(dialog, new object[] { null, null });
            Check("Se eliminan y la lista se actualiza", string.Join(",", list.Items.Cast<RemovedMenuEntry>().Select(entry => entry.Name).Order()) == "Oculta,Sana" && !File.Exists(path));

            using (new FileStream(healthy, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Check("Si no se puede borrar, se dice y sigue ahí", Delete(new RemovedMenuEntry { Id = "sana", Name = "Sana", ModernScope = "x" }) && driver.Error.Contains("«Sana»") && File.Exists(healthy));
            }
            Check("Sin identificador no se borra nada", Fails(() => RemovedEntryStore.Forget("")) && Copies().Count == 2);

            var question = new MessageDialog("x", "y", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No, "Eliminar definitivamente", "Cancelar");
            Button cancel = ((StackPanel)question.FindName("Buttons")).Children.Cast<Button>().Single(button => button.IsDefault);
            Check("El botón por defecto es Cancelar", (string)cancel.Content == "Cancelar" && cancel.IsCancel);
        }

        private static bool Fails(Action action)
        {
            try
            {
                action();
                return false;
            }
            catch (ArgumentException)
            {
                return true;
            }
        }

        private static string Menus(ModernServiceChecks.Context context) => context.Titles() + SubmenuChecks.Dump(@"Software\Classes\*\shell");

        private static void Go(WindowDriver driver, CopyDestination destination)
        {
            driver.Call("OpenDestination", destination);
            driver.Show();
        }
    }
}
