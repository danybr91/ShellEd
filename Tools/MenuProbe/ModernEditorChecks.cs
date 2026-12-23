using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Edición de las entradas propias en la vista moderna, sin instalar nada.</summary>
    internal static class ModernEditorChecks
    {
        public static void Run()
        {
            using var registry = new TestRegistry();
            using var folder = new TestFolder();
            var context = new ModernServiceChecks.Context(folder.Path);
            context.Service.InstallCertificate(null, CancellationToken.None);
            var driver = CreateDriver(context);
            var window = driver.Window;
            var classic = driver.Get<Dictionary<MenuEditorMode, ObservableCollection<MenuEntry>>>("entriesByMode");
            string classicBefore = string.Join(",", classic.Values.Select(entries => entries.Count));

            driver.Call("AddCommand_Click", null, null);
            Check("La entrada nueva se puede editar", window.CanEditSelection && window.SelectedEntry is OwnModernMenuEntry && driver.Names() == "Nueva entrada");
            Check("Se aplica solo al menú en el que se crea", window.SelectedEntryScope == "Se aplica a: Todos los archivos");
            Check("No se guarda sin programa", !MenuEntryValidator.TryValidate(new[] { driver.Entries }, out _));
            window.SelectedEntry.Name = "Bloc";
            window.SelectedEntry.Executable = "script.bat";
            Check("No se admiten archivos .bat", !MenuEntryValidator.TryValidate(new[] { driver.Entries }, out string error) && error.Contains(".bat")
                && CommandValidationService.GetWarning(window.SelectedEntry).Contains(".bat"));
            window.SelectedEntry.Executable = "notepad.exe";
            Check("Un programa válido no da avisos", CommandValidationService.GetWarning(window.SelectedEntry) == null);
            Check("Sin guardar no tiene identificador", window.SelectedEntry.Badge == null);
            Check("Se guarda", Save(driver) && context.Titles() == "1:Bloc" && !window.CanUndo);
            Check("Al guardar muestra el identificador de su hueco", driver.Find("Bloc").Badge == "Menú 001");

            driver.Call("AddMenu_Click", null, null);
            window.SelectedEntry.Name = "Herramientas";
            Check("Un menú vacío se guarda y queda marcado", Save(driver) && context.Titles() == "1:Bloc,2:Herramientas" && !window.CanUndo
                && driver.Find("Herramientas").IsEmptyMenu && !driver.Find("Bloc").IsEmptyMenu && context.Storage.Load(out _)[1].Node.Children?.Count == 0);
            driver.Call("ReloadModernMenu");
            Check("Al volver a cargarlo sigue siendo un menú", driver.Find("Herramientas").IsEmptyMenu);
            driver.Open("Herramientas");
            driver.Call("AddEntryMenu_Opened", null, null);
            Check("Dentro de un submenú no se ofrece otro", ((MenuItem)window.FindName("AddMenuItem")).Visibility == Visibility.Collapsed);
            driver.Call("AddMenu_Click", null, null);
            Check("Tampoco se puede crear", driver.Entries.Count == 0);
            foreach (string name in new[] { "Uno", "Dos" })
            {
                driver.Call("AddCommand_Click", null, null);
                window.SelectedEntry.Name = name;
                window.SelectedEntry.Executable = "notepad.exe";
            }
            driver.Show();
            driver.Call("MoveSelected", -1);
            Check("Los comandos del submenú se ordenan", driver.Names() == "Dos,Uno");
            driver.Call("DuplicateSelectedEntry");
            Check("Un comando del submenú se duplica a su lado", driver.Names() == "Dos,Dos - copia,Uno");
            Check("El ámbito es el del menú que lo contiene", window.SelectedEntryScope == "Se aplica a: Todos los archivos");
            driver.Call("CloseSubmenu");
            driver.Show();
            Save(driver);
            ModernMenuNode saved = context.Storage.Load(out _)[1].Node;
            Check("El submenú se guarda con sus comandos", saved.Title == "Herramientas" && saved.Executable == null
                && string.Join(",", saved.Children.Select(child => child.Title)) == "Dos,Dos - copia,Uno" && saved.Children[0].Places == null);

            driver.Selected = driver.Find("Herramientas");
            driver.Call("MoveSelected", -1);
            Check("Ordenar se puede deshacer", driver.Names() == "Herramientas,Bloc" && Undo(driver) && driver.Names() == "Bloc,Herramientas");
            driver.Call("RedoLastChange");
            Save(driver);
            driver.Selected = driver.Find("Bloc");
            window.SelectedEntry.Name = "Bloc de notas";
            Save(driver);
            Check("Tras ordenar y guardar, editar cambia la entrada correcta", context.Titles() == "1:Herramientas,2:Bloc de notas"
                && driver.Find("Bloc de notas").Badge == "Menú 002" && driver.Find("Herramientas").Children.All(child => child.Badge == null));

            const string preferences = @"Software\Microsoft\Windows\CurrentVersion\Explorer\ContextMenu\Preferences\";
            string Placement(object enabled, object showExtensions = null)
            {
                using (var key = Registry.CurrentUser.CreateSubKey(preferences + @"extensions\ShellEd.Menu.002_t9ga3bpkcrfzr"))
                {
                    if (enabled == null) key.DeleteValue("Enabled", false);
                    else key.SetValue("Enabled", enabled);
                }
                using (var key = Registry.CurrentUser.CreateSubKey(preferences + "ShowExtensions"))
                {
                    if (showExtensions == null) key.DeleteValue("Enabled", false);
                    else key.SetValue("Enabled", showExtensions);
                }
                ((OwnModernMenuEntry)driver.Find("Bloc de notas")).UpdatePlacement();
                return driver.Find("Bloc de notas").PlacementText;
            }
            Check("Dice dónde sale según Windows, y nada si no se sabe", Placement(1) == "Principal" && Placement(0) == "Extensiones"
                && Placement(0, 1) == "Extensiones" && Placement(0, 0) == null && Placement("x") == null && Placement(null) == null
                && driver.Find("Herramientas").PlacementText == null);
            byte[] hash = SHA256.HashData(Encoding.Unicode.GetBytes(ModernCertificate.Subject));
            string bits = string.Concat(hash.Take(8).Select(value => Convert.ToString(value, 2).PadLeft(8, '0'))) + "0";
            string publisher = string.Concat(Enumerable.Range(0, 13).Select(index => "0123456789abcdefghjkmnpqrstvwxyz"[Convert.ToInt32(bits.Substring(index * 5, 5), 2)]));
            Check("El nombre de familia corresponde al certificado", ModernPackageBuilder.GetFamilyName(7) == "ShellEd.Menu.007_" + publisher);

            driver.Selected = driver.Find("Herramientas");
            driver.Call("DuplicateSelectedEntry");
            Save(driver);
            Check("Duplicar un menú copia su contenido", context.Titles() == "1:Herramientas,2:Herramientas - copia,3:Bloc de notas"
                && context.Storage.Load(out _)[1].Node.Children.Count == 3);

            driver.Call("SetContextTarget", MenuEditorMode.Folder, false, false);
            Check("En las carpetas no salen las de archivos", driver.Entries.Count == 0 && !window.CanUndo);
            driver.Call("AddCommand_Click", null, null);
            window.SelectedEntry.Name = "Carpeta";
            window.SelectedEntry.Executable = "notepad.exe";
            Save(driver);
            driver.Call("SetContextTarget", MenuEditorMode.File, false, false);
            driver.Show();
            Check("Al volver a los archivos siguen en su sitio", driver.Names() == "Herramientas,Herramientas - copia,Bloc de notas");

            driver.Selected = driver.Find("Herramientas - copia");
            driver.Call("Remove_Click", null, null);
            Check("Quitar es definitivo y no deja nada pendiente", driver.Entries.Count == 2 && !window.CanUndo && !window.CanRedo);
            Check("Quitar conserva una copia", context.Titles() == "1:Herramientas,3:Bloc de notas,4:Carpeta" && context.Service.LoadRemoved().Count == 1);
            context.Service.Restore(context.Service.LoadRemoved()[0]);
            driver.Call("ReloadModernMenu");
            Check("Una quitada se recupera en su menú", driver.Names() == "Herramientas,Bloc de notas,Herramientas - copia");

            driver.Open("Herramientas");
            driver.Selected = driver.Find("Uno");
            window.SelectedEntry.Name = "Uno pendiente";
            driver.Call("AddCommand_Click", null, null);
            window.SelectedEntry.Name = "Sin guardar";
            driver.Call("Remove_Click", null, null);
            Check("Quitar algo sin guardar no toca lo guardado", driver.Names() == "Dos,Dos - copia,Uno pendiente"
                && Children(context, 0) == "Dos,Dos - copia,Uno" && context.Service.LoadRemoved().Count == 0);
            driver.Selected = driver.Find("Dos");
            driver.Call("Remove_Click", null, null);
            Check("Dentro de un submenú se quita ya, y lo pendiente de otro no se guarda ni se pierde", Children(context, 0) == "Dos - copia,Uno"
                && driver.Names() == "Dos - copia,Uno pendiente" && window.CanUndo);
            Undo(driver);
            Check("Lo pendiente se puede deshacer, y lo quitado no vuelve", driver.Names() == "Dos - copia,Uno" && !window.CanUndo);
            driver.Call("RedoLastChange");
            driver.Selected = driver.Find("Uno pendiente");
            driver.Call("Remove_Click", null, null);
            Check("Quitar lo que tenía cambios se los lleva", Children(context, 0) == "Dos - copia" && !window.CanUndo && !window.CanRedo);
            driver.Selected = driver.Find("Dos - copia");
            driver.Call("Remove_Click", null, null);
            Check("Al quitar el último, el menú queda vacío", Children(context, 0) == "" && !window.CanUndo);
            driver.Call("CloseSubmenu");
            var removedChildren = context.Service.LoadRemoved();
            Check("Hay una copia de cada comando, con su menú", removedChildren.Count == 3 && removedChildren.All(entry => entry.Scope.Contains("Dentro de «Herramientas»")
                && !context.Service.NeedsSlot(entry)) && removedChildren.Any(entry => entry.Name == "Uno"));
            foreach (var entry in removedChildren.OrderBy(entry => entry.Name).ToList()) context.Service.Restore(entry);
            Check("Al recuperarlos vuelven a su menú, sin ocupar huecos", Children(context, 0) == "Dos,Dos - copia,Uno" && context.Service.LoadRemoved().Count == 0
                && context.Storage.Load(out _)[0].Node.Children.All(child => child.Menu == null && child.Places == null));
            driver.Call("ReloadModernMenu");

            driver.Show();
            context.Registrar.FailRemoval = true;
            Check("Si no se puede quitar, sigue en su sitio", ModernPackageChecks.Fails(() => context.Service.Remove(1)) && Children(context, 0) == "Dos,Dos - copia,Uno"
                && context.Service.LoadRemoved().Count == 0);
            context.Registrar.FailRemoval = false;

            driver.Show();
            driver.Selected = driver.Find("Bloc de notas");
            window.SelectedEntry.Name = "Sin guardar";
            driver.Call("DiscardPendingChanges");
            Check("Descartar devuelve el nombre guardado", driver.Find("Bloc de notas") != null);

            Check("Las entradas propias no aparecen en el menú clásico", ModernMenuSlots.IsOwnClass(ModernMenuSlots.GetClassId(3).ToString("B"))
                && !ModernMenuSlots.IsOwnClass("{09799afb-ad67-11d1-abcd-00c04fc30936}"));
            driver.Set("isModernMenu", false);
            driver.Call("SetMode", MenuEditorMode.Extended);
            Check("Ni en las listas del clásico, que no ha cambiado", !driver.Entries.OfType<OwnModernMenuEntry>().Any()
                && string.Join(",", classic.Values.Select(entries => entries.Count)) == classicBefore);
            driver.ClearHistory();
        }

        /// <summary>Ventana en la vista moderna que guarda en una carpeta de prueba.</summary>
        internal static WindowDriver CreateDriver(ModernServiceChecks.Context context)
        {
            var driver = new WindowDriver();
            driver.Set("modernMenu", context.Service);
            driver.Set("isModernMenu", true);
            driver.Call("ReloadModernMenu");
            return driver;
        }

        private static string Children(ModernServiceChecks.Context context, int index) =>
            string.Join(",", context.Storage.Load(out _)[index].Node.Children.Select(child => child.Title));

        private static bool Save(WindowDriver driver)
        {
            driver.Show();
            return (bool)driver.Call("SaveChanges");
        }

        private static bool Undo(WindowDriver driver)
        {
            driver.Call("UndoLastChange");
            return true;
        }
    }
}
