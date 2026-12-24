using System;
using System.Linq;
using System.Threading;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Entradas que salen solo en los archivos de una extensión.</summary>
    internal static class ScopeChecks
    {
        private static readonly CopyDestination Files = new("Todos los archivos", false, MenuEditorMode.File);
        private static readonly CopyDestination Json = new("Archivos .json", false, MenuEditorMode.File, false, ".json");
        private static readonly CopyDestination Desktop = new("Solo el Escritorio", false, MenuEditorMode.Background, true);

        public static void Run()
        {
            using var registry = new TestRegistry();
            using var folder = new TestFolder();
            var context = new ModernServiceChecks.Context(folder.Path);
            context.Service.InstallCertificate(null, CancellationToken.None);
            var driver = ModernEditorChecks.CreateDriver(context);
            foreach (bool isModern in new[] { false, true }) RunNew(driver, isModern);
        }

        /// <summary>Lo que se crea en una extensión es solo de ella, y sigue ahí al salir y volver.</summary>
        private static void RunNew(WindowDriver driver, bool isModern)
        {
            string type = isModern ? "Moderno: " : "Clásico: ";
            foreach (CopyDestination place in new[] { Json, Desktop })
            {
                Go(driver, place with { IsModern = isModern });
                driver.AddCommand("Suelta");
                string scope = "Se aplica a: " + place.Name;
                Check(type + "un comando nuevo es solo de " + place.Name, driver.Window.SelectedEntryScope == scope);
                AddMenu(driver, "Menu");
                Check(type + "y un menú también", driver.Window.SelectedEntryScope == scope && driver.Save());
                Go(driver, Files with { IsModern = isModern });
                Check(type + "no sale en otro sitio", driver.Names() == "");
                Go(driver, place with { IsModern = isModern });
                Check(type + "al volver sigue ahí y no hay nada pendiente", driver.Names() == "Suelta,Menu" && driver.Window.PendingCount == 0 && driver.Save()
                    && driver.Names() == "Suelta,Menu");
            }
        }

        private static void AddMenu(WindowDriver driver, string name)
        {
            driver.Call("AddMenu_Click", null, null);
            driver.Selected.Name = name;
            driver.Show();
        }

        private static void Go(WindowDriver driver, CopyDestination destination)
        {
            driver.Call("OpenDestination", destination);
            driver.Show();
        }
    }
}
