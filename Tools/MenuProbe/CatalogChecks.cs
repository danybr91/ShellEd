using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>La lista de aplicaciones se actualiza al instalar o quitar paquetes y con «Refrescar».</summary>
    internal static class CatalogChecks
    {
        private const string Packages = @"Software\Paquetes";

        public static void Run()
        {
            using var registry = new TestRegistry();
            using (var packages = Registry.CurrentUser.CreateSubKey(Packages))
            using (var watcher = new PackageChangeWatcher(Packages))
            using (var changed = new AutoResetEvent(false))
            {
                watcher.Changed += () => changed.Set();
                Check("Sin cambios no hay avisos", !changed.WaitOne(300));
                packages.CreateSubKey("Uno").Dispose();
                Check("Avisa al instalar un paquete", changed.WaitOne(3000));
                changed.WaitOne(300);
                packages.CreateSubKey("Dos").Dispose();
                Check("Avisa también del siguiente", changed.WaitOne(3000));
                changed.WaitOne(300);
                packages.DeleteSubKey("Uno");
                Check("Avisa al quitar un paquete", changed.WaitOne(3000));
                watcher.Dispose();
                packages.CreateSubKey("Tres").Dispose();
                Check("Al cerrar deja de avisar", !changed.WaitOne(500));
            }
            using (new PackageChangeWatcher(@"Software\No existe"))
            {
                Check("Sin la clave de Windows no falla", true);
            }

            var old = new List<ModernMenuEntry> { new("Paquete", "Verbo", "*", "{1}") };
            Check("Dos listas iguales no obligan a actualizar",
                ModernMenuCatalog.HasSameEntries(old, new[] { new ModernMenuEntry("Paquete", "Verbo", "*", "{1}") }));
            Check("Una aplicación nueva se detecta",
                !ModernMenuCatalog.HasSameEntries(old, new[] { old[0], new ModernMenuEntry("Otro", "Verbo", "*", "{2}") }));
            Check("Una aplicación quitada se detecta", !ModernMenuCatalog.HasSameEntries(old, Array.Empty<ModernMenuEntry>()));

            var driver = new WindowDriver();
            foreach (bool modern in new[] { false, true })
            {
                driver.Set("isModernMenu", modern);
                SetCatalog(driver, old);
                driver.Get<Dictionary<string, Task>>("modernTitleReads")["prueba"] = Task.CompletedTask;
                driver.Call("RefreshPreview_Click", null, null);
                Check($"«Refrescar» vuelve a leer las aplicaciones en la vista {(modern ? "moderna" : "clásica")}",
                    driver.Get<object>("modernCatalogTask") == null
                    && driver.Get<Dictionary<string, Task>>("modernTitleReads").Count == 0);
            }

            // Esta lectura consulta los paquetes reales, sin cambiar nada.
            object stale = SetCatalog(driver, old);
            driver.Get<Dictionary<string, Task>>("modernTitleReads")["prueba"] = Task.CompletedTask;
            driver.Call("ReloadModernCatalog");
            Check("Al cambiar los paquetes se sustituye la lista anterior",
                WaitFor(() => driver.Get<Dictionary<string, Task>>("modernTitleReads").Count == 0, 30000)
                && !ReferenceEquals(driver.Get<object>("modernCatalogTask"), stale));
        }

        private static object SetCatalog(WindowDriver driver, IList<ModernMenuEntry> entries)
        {
            var task = Task.FromResult((entries, 0));
            driver.Set("modernCatalogTask", task);
            return task;
        }
    }
}
