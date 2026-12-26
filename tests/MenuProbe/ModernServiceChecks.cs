using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using static ShellEd.Probe.ModernPackageChecks;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Guardado de las entradas modernas, con carpetas de prueba y sin registrar paquetes.</summary>
    internal static class ModernServiceChecks
    {
        public static void RunEntries()
        {
            using var folder = new TestFolder();
            var context = new Context(folder.Path);
            ModernMenuService service = context.Service;
            Check("Sin certificado no se puede agregar, y no se escribe nada",
                Fails(() => service.Save(New("Uno"))) && context.Storage.GetUsedSlots().Count == 0);
            service.InstallCertificate(null, CancellationToken.None);
            Check("El certificado queda disponible", service.GetCertificateState() == ModernCertificateState.Valid);

            service.Save(New("Uno", "Dos", "Tres"));
            Check("Se agregan en huecos seguidos", context.Titles() == "1:Uno,2:Dos,3:Tres" && context.Registrar.Slots() == "1,2,3");
            Check("El componente se copia antes de registrar", File.Exists(Path.Combine(context.Storage.Component, "componente.dll"))
                && context.Registrar.Log[0] == "cerrar" && context.Registrar.Log[1] == "registrar 1,2,3");
            string logo = Path.Combine(context.Storage.Root, "logo.png");
            Check("El icono queda donde lo busca Windows", File.Exists(logo));
            context.Registrar.Log.Clear();

            var entries = service.Load(out _).ToList();
            entries[1].Node.Title = "Dos cambiada";
            service.Save(entries);
            Check("Editar no toca los paquetes", context.Titles() == "1:Uno,2:Dos cambiada,3:Tres" && context.Registrar.Log.Count == 0);
            service.Save(new[] { entries[2], entries[0], entries[1] });
            Check("Ordenar tampoco", context.Titles() == "1:Tres,2:Uno,3:Dos cambiada" && context.Registrar.Log.Count == 0);
            DateTime written = File.GetLastWriteTimeUtc(context.Storage.GetDataPath(1));
            Thread.Sleep(30);
            service.Save(service.Load(out _).ToList());
            Check("Guardar sin cambios no escribe nada", File.GetLastWriteTimeUtc(context.Storage.GetDataPath(1)) == written);

            entries = service.Load(out _).ToList();
            entries.RemoveAt(1);
            Check("Al quitar una se conserva una copia", service.Save(entries).Errors.Count == 0 && context.Titles() == "1:Tres,3:Dos cambiada"
                && context.Registrar.Slots() == "1,3" && service.LoadRemoved().Single().Name == "Uno");
            entries = service.Load(out _).ToList();
            entries.Insert(1, (0, new ModernMenuNode { Title = "Nueva" }));
            service.Save(entries);
            Check("Una nueva reutiliza el hueco libre y respeta su sitio", context.Titles() == "1:Tres,2:Nueva,3:Dos cambiada");
            service.Save(service.Load(out _).Append((0, service.ReadRemoved(service.LoadRemoved()[0].Id))).ToList());
            service.DeleteRemoved(service.LoadRemoved()[0].Id);
            Check("Una quitada se puede recuperar", context.Titles() == "1:Tres,2:Nueva,3:Dos cambiada,4:Uno" && service.LoadRemoved().Count == 0);

            string before = context.Titles();
            context.Registrar.FailOn = 6;
            entries = service.Load(out _).ToList();
            entries[0].Node.Title = "No debe quedar";
            entries.Insert(0, (0, new ModernMenuNode { Title = "A" }));
            entries.Add((0, new ModernMenuNode { Title = "B" }));
            Check("Si falla un registro se deshace todo", Fails(() => service.Save(entries)) && context.Titles() == before
                && context.Registrar.Slots() == "1,2,3,4");
            context.Registrar.FailOn = 0;

            context.Registrar.FailRemoval = true;
            entries = service.Load(out _).ToList();
            entries.RemoveAt(0);
            IReadOnlyDictionary<int, string> errors = service.Save(entries).Errors;
            Check("Si no se puede quitar una, sigue en su sitio y se explica",
                errors.Count == 1 && errors.ContainsKey(1) && context.Titles() == before && service.LoadRemoved().Count == 0);
            context.Registrar.FailRemoval = false;

            File.WriteAllText(context.Storage.GetDataPath(5), "{ dañado");
            entries = service.Load(out int unreadable).ToList();
            entries.Add((0, new ModernMenuNode { Title = "Quinta" }));
            service.Save(entries);
            Check("Un archivo dañado se conserva y su hueco no se reutiliza", unreadable == 1
                && File.ReadAllText(context.Storage.GetDataPath(5)) == "{ dañado" && context.Titles().EndsWith("6:Quinta"));
            Check("No se guarda sobre entradas que ya no están",
                Fails(() => service.Save(new[] { (150, new ModernMenuNode { Title = "Perdida" }) })));

            var many = service.Load(out _).ToList();
            many.AddRange(Enumerable.Range(0, ModernMenuSlots.Count - 5).Select(number => (0, new ModernMenuNode { Title = "M" + number })));
            Check("Al superar los huecos se avisa y no se guarda nada", Fails(() => service.Save(many)) && context.Storage.GetUsedSlots().Count == 6);

            many.RemoveAt(many.Count - 1);
            service.Save(many);
            Check("Con todos los huecos ocupados no cabe otra", service.GetUsedCount() == ModernMenuSlots.Count && Fails(() => service.Save(
                service.Load(out _).Append((0, new ModernMenuNode { Title = "De más" })).ToList())));
            context.Registrar.Log.Clear();
            entries = service.Load(out _).ToList();
            string freed = entries[^1].Node.Title;
            entries[^1] = (0, new ModernMenuNode { Title = "En su lugar" });
            service.Save(entries);
            Check("Cambiar una por otra aprovecha su hueco y conserva la copia", service.GetUsedCount() == ModernMenuSlots.Count
                && context.Titles().EndsWith(":En su lugar") && service.LoadRemoved()[0].Name == freed
                && !context.Registrar.Log.Any(line => line.StartsWith("registrar")));
            entries = service.Load(out _).ToList();
            entries.RemoveAt(entries.Count - 1);
            service.Save(entries);
            Check("Al quitar una su hueco queda libre", service.GetUsedCount() == ModernMenuSlots.Count - 1);

            File.WriteAllText(Path.Combine(context.Source, "componente.dll"), "versión nueva");
            context.Registrar.Log.Clear();
            File.Delete(logo);
            service.UpdateComponent();
            service.UpdateComponent();
            Check("El icono se repone al iniciar ShellEd", File.Exists(logo));
            Check("El componente se actualiza una sola vez al cambiar", context.Registrar.Log.Count == 1
                && File.ReadAllText(Path.Combine(context.Storage.Component, "componente.dll")) == "versión nueva");
        }

        public static void RunRenewal()
        {
            using var folder = new TestFolder();
            var context = new Context(folder.Path);
            ModernMenuService service = context.Service;
            context.Trust.Reject = true;
            Check("Si se rechaza el permiso no queda nada", Fails(() => service.InstallCertificate(null, CancellationToken.None))
                && service.GetCertificateState() == ModernCertificateState.Missing && context.ReserveCount == 0);
            context.Trust.Reject = false;
            service.InstallCertificate(null, CancellationToken.None);
            string first = service.FindCertificate().Thumbprint;
            service.Save(New("Uno"));

            context.Trust.Reject = true;
            Check("Rechazar una renovación conserva el certificado y su reserva",
                Fails(() => service.InstallCertificate(null, CancellationToken.None))
                && service.FindCertificate().Thumbprint == first && context.ReserveCount == 1);
            context.Trust.Reject = false;
            context.Trust.Calls = 0;
            service.InstallCertificate(null, CancellationToken.None);
            Check("Renovar pide un solo permiso y deja un solo certificado y una reserva", context.Trust.Calls == 1
                && context.Trust.Items.Count == 1 && service.FindCertificate().Thumbprint != first && context.ReserveCount == 1);
            var entries = service.Load(out _).ToList();
            entries.Add((0, new ModernMenuNode { Title = "Dos" }));
            service.Save(entries);
            Check("Tras renovar, lo anterior pasa al paquete nuevo y se puede agregar", context.Titles() == "1:Uno,2:Dos"
                && !context.Registrar.Packages[1].Contains(first) && !context.Registrar.Packages[2].Contains(first));

            string second = service.FindCertificate().Thumbprint;
            string data = context.Storage.ReadText(1) + context.Storage.ReadText(2);
            context.Registrar.FailOn = 1;
            context.Registrar.Log.Clear();
            IList<string> errors = service.InstallCertificate(null, CancellationToken.None);
            Check("Si una no se puede actualizar, conserva su paquete y se siguen actualizando las demás", errors.Count == 1
                && context.Registrar.Packages[1].Contains(second) && !context.Registrar.Packages[2].Contains(second)
                && service.GetCertificateState() == ModernCertificateState.Valid);
            Check("Actualizar no las quita ni cambia sus datos", data == context.Storage.ReadText(1) + context.Storage.ReadText(2)
                && string.Join(",", context.Registrar.Log) == "actualizar 1,2");
            context.Registrar.FailOn = 0;

            service.RemoveCertificate();
            Check("Al quitar el certificado las entradas siguen", context.Trust.Items.Count == 0 && context.ReserveCount == 0
                && context.Titles() == "1:Uno,2:Dos" && context.Registrar.Slots() == "1,2");
            entries = service.Load(out _).ToList();
            context.Registrar.Log.Clear();
            entries[0].Node.Executable = "calc.exe";
            entries[0].Node.Places = new List<string> { "folder" };
            service.Save(new[] { entries[1], entries[0] });
            Check("Sin certificado se pueden ordenar y cambiar el comando y el sitio", context.Titles() == "1:Dos,2:Uno"
                && context.Storage.ReadText(2).Contains("calc.exe") && context.Registrar.Log.Count == 0);
            Check("Sin certificado no se puede añadir", Fails(() => service.Save(service.Load(out _).Append((0, new ModernMenuNode { Title = "X" })).ToList())));
            entries = service.Load(out _).ToList();
            entries[0].Node.Title = "Uno cambiada";
            service.Save(entries.Take(1).ToList());
            Check("Una quitada no se recupera sin certificado", Fails(() => service.Save(service.Load(out _).Append((0, service.ReadRemoved(service.LoadRemoved()[0].Id))).ToList())) && service.LoadRemoved().Count == 1);
            Check("Sin certificado se pueden editar y quitar", context.Titles() == "1:Uno cambiada" && context.Registrar.Slots() == "1");
            context.Registrar.Log.Clear();
            service.InstallCertificate(null, CancellationToken.None);
            Check("Al volver a instalarlo, la que quedaba pasa al paquete nuevo", context.Titles() == "1:Uno cambiada"
                && context.Registrar.Packages[1].Contains(service.FindCertificate().Thumbprint) && string.Join(",", context.Registrar.Log) == "actualizar 1");
        }

        /// <summary>De una reserva de 200 huecos, como la de las primeras versiones, a la de ahora.</summary>
        public static void RunMigration()
        {
            using var folder = new TestFolder();
            var context = new Context(folder.Path);
            ModernMenuService service = context.Service;
            service.InstallCertificate(null, CancellationToken.None);
            string first = service.FindCertificate().Thumbprint;
            string OldPackage(int slot) => Path.Combine(context.Storage.Reserves, first, ModernPackageBuilder.GetPackageName(slot) + ".msix");
            for (int slot = 1; slot <= ModernMenuSlots.Maximum; slot++)
            {
                if (!File.Exists(OldPackage(slot))) File.WriteAllText(OldPackage(slot), "antiguo");
            }
            foreach (int slot in new[] { 1, 2, 120 })
            {
                context.Storage.WriteText(slot, new ModernMenuNode { Title = "E" + slot }.ToJson());
                context.Registrar.Packages[slot] = OldPackage(slot);
            }
            Check("La reserva antigua sigue sirviendo sin renovar", service.GetCertificateState() == ModernCertificateState.Valid && service.GetUsedCount() == 3);
            var entries = service.Load(out _).ToList();
            entries.Add((0, new ModernMenuNode { Title = "Nueva" }));
            service.Save(entries);
            Check("Una nueva usa un hueco de los actuales", context.Registrar.Slots() == "1,2,3,120");

            context.Trust.Calls = 0;
            service.InstallCertificate(null, CancellationToken.None);
            string second = service.FindCertificate().Thumbprint;
            Check("Renovar pide un solo permiso y actualiza lo registrado, menos el hueco 120, que sigue como estaba", context.Trust.Calls == 1
                && context.Trust.Items.Count == 1 && context.ReserveCount == 1 && context.Registrar.Slots() == "1,2,3,120"
                && context.Registrar.Packages.All(item => item.Value.Contains(item.Key == 120 ? first : second)) && service.Load(out _).Count == 4);

            entries = service.Load(out _).ToList();
            entries.RemoveAll(entry => entry.Slot is 2 or 120);
            service.Save(entries);
            Check("Al quitarlas, los dos huecos se liberan", context.Registrar.Slots() == "1,3" && service.GetUsedCount() == 2);
            entries = service.Load(out _).ToList();
            entries.Add((0, new ModernMenuNode { Title = "Otra" }));
            entries.Add((0, new ModernMenuNode { Title = "Más" }));
            service.Save(entries);
            Check("El hueco antiguo se repone con el paquete nuevo, y el 120 no vuelve", context.Registrar.Slots() == "1,2,3,4"
                && context.Registrar.Packages[2].Contains(second) && context.Registrar.Packages[4].Contains(second));

            context.Storage.WriteText(120, new ModernMenuNode { Title = "Antigua" }.ToJson());
            entries = service.Load(out _).ToList();
            entries.AddRange(Enumerable.Range(0, ModernMenuSlots.Count - 4).Select(number => (0, new ModernMenuNode { Title = "M" + number })));
            Check("Un hueco antiguo ocupado cuenta para el máximo", Fails(() => service.Save(entries)));
            entries.RemoveAt(entries.Count - 1);
            service.Save(entries);
            Check("Y con él se llega justo al máximo", service.GetUsedCount() == ModernMenuSlots.Count);
        }

        /// <summary>Reservas firmadas por la 1.0.0, cuyos paquetes cargan el componente con su nombre anterior.</summary>
        public static void RunOldComponent()
        {
            using (var folder = new TestFolder())
            {
                var context = new Context(folder.Path);
                ModernMenuService service = context.Service;
                service.InstallCertificate(null, CancellationToken.None);
                string first = service.FindCertificate().Thumbprint;
                Check("Con la reserva actual no se pide nada", service.GetCertificateState() == ModernCertificateState.Valid
                    && Describe(service) == $"Certificado instalado. Caduca el {service.FindCertificate().NotAfter:dd/MM/yyyy}.|");

                MakeOld(context, first);
                Check("Una reserva con el componente anterior no sirve", service.GetCertificateState() == ModernCertificateState.Missing && service.HasAnyCertificate());
                Check("Configuración lo avisa en el recuadro, sin repetir el texto ni el botón", Describe(service) == "aviso");
                Check("No se agregan entradas con ella ni se escribe nada", Fails(() => service.Save(New("Uno")))
                    && context.Storage.GetUsedSlots().Count == 0 && context.Registrar.Packages.Count == 0);

                context.Trust.Calls = 0;
                service.InstallCertificate(null, CancellationToken.None);
                Check("Sin entradas, renovar pide un solo permiso y cambia la reserva", context.Trust.Calls == 1 && context.Trust.Items.Count == 1
                    && context.ReserveCount == 1 && service.GetCertificateState() == ModernCertificateState.Valid && service.FindCertificate().Thumbprint != first);
                service.Save(New("Uno"));
                Check("Y las nuevas usan el componente actual", context.Titles() == "1:Uno" && UsesComponent(context, 1, "ExplorerExtension"));
            }

            using (var folder = new TestFolder())
            {
                var context = new Context(folder.Path);
                ModernMenuService service = context.Service;
                service.InstallCertificate(null, CancellationToken.None);
                service.Save(New("Uno", "Dos"));
                MakeOld(context, service.FindCertificate().Thumbprint);
                Check("Las entradas de la 1.0.0 usan el componente anterior", UsesComponent(context, 1, "ModernMenu") && UsesComponent(context, 2, "ModernMenu"));

                var entries = service.Load(out _).ToList();
                entries[0].Node.Title = "Uno cambiada";
                context.Registrar.Log.Clear();
                service.Save(entries);
                Check("Antes de renovar se pueden editar", context.Titles() == "1:Uno cambiada,2:Dos" && context.Registrar.Log.Count == 0);
                Check("Pero no agregar otras", Fails(() => service.Save(service.Load(out _).Append((0, new ModernMenuNode { Title = "Tres" })).ToList()))
                    && context.Titles() == "1:Uno cambiada,2:Dos");

                string data = context.Storage.ReadText(1) + context.Storage.ReadText(2);
                context.Trust.Calls = 0;
                context.Registrar.Log.Clear();
                IList<string> errors = service.InstallCertificate(null, CancellationToken.None);
                Check("Al renovar pasan a los paquetes nuevos sin perder sus datos", errors.Count == 0 && context.Trust.Calls == 1
                    && string.Join(",", context.Registrar.Log) == "actualizar 1,2" && data == context.Storage.ReadText(1) + context.Storage.ReadText(2)
                    && UsesComponent(context, 1, "ExplorerExtension") && UsesComponent(context, 2, "ExplorerExtension"));
                Check("Después ya no se pide nada", service.GetCertificateState() == ModernCertificateState.Valid);
            }
        }

        /// <summary>El certificado ya ha cambiado, pero alguna entrada sigue con su paquete anterior.</summary>
        public static void RunPendingRenewal()
        {
            using (var folder = new TestFolder())
            {
                var context = new Context(folder.Path);
                ModernMenuService service = context.Service;
                service.InstallCertificate(null, CancellationToken.None);
                service.Save(New("Uno", "Dos", "Tres"));
                string first = service.FindCertificate().Thumbprint;
                context.Storage.WriteText(120, new ModernMenuNode { Title = "Antigua" }.ToJson());
                context.Registrar.Packages[120] = "antiguo";
                MakeOld(context, first);
                string data = context.Data();

                context.Trust.Interrupt = true;
                context.Registrar.Log.Clear();
                Check("La renovación se interrumpe con el certificado ya cambiado", Fails(() => service.InstallCertificate(null, CancellationToken.None))
                    && context.Trust.Items.Count == 1 && service.FindCertificate().Thumbprint != first && context.Registrar.Log.Count == 0);
                service = context.CreateService();
                string second = service.FindCertificate().Thumbprint;
                Check("Al volver a abrir ShellEd se detecta que quedan entradas", service.GetCertificateState() == ModernCertificateState.Valid
                    && service.GetRenewal() == ModernRenewal.Entries && data == context.Data());
                Check("Configuración lo avisa y sigue mostrando el estado del certificado", Describe(service) == "entradas");

                context.Trust.Calls = 0;
                context.Registrar.FailOn = 2;
                IList<string> errors = service.UpdatePendingEntries();
                Check("Al reintentar, si falla una se actualizan las demás", errors.Count == 1 && context.Updates() == "actualizar 1,2,3"
                    && context.Registrar.Packages[1].Contains(second) && context.Registrar.Packages[2].Contains(first) && context.Registrar.Packages[3].Contains(second));
                Check("Y se sigue avisando de la que falta", service.GetRenewal() == ModernRenewal.Entries && Describe(service) == "entradas");

                context.Registrar.FailOn = 0;
                context.Registrar.Log.Clear();
                Check("El siguiente intento solo actualiza la que falta", service.UpdatePendingEntries().Count == 0 && context.Updates() == "actualizar 2"
                    && context.Registrar.Packages[2].Contains(second));
                Check("Reintentar no pide permiso ni crea otro certificado", context.Trust.Calls == 0 && context.ReserveCount == 1
                    && service.FindCertificate().Thumbprint == second && data == context.Data());
                Check("El hueco 120 no se puede actualizar y no deja el aviso puesto", context.Registrar.Packages[120] == "antiguo"
                    && service.GetRenewal() == ModernRenewal.None && Describe(service).StartsWith("Certificado instalado."));
                context.Registrar.Log.Clear();
                Check("Sin nada pendiente, reintentar no hace nada", service.UpdatePendingEntries().Count == 0 && context.Registrar.Log.Count == 0);
                context.Registrar.Packages.Remove(1);
                Check("Una que Windows ya no tiene no cuenta como pendiente", service.GetRenewal() == ModernRenewal.None);

                MakeOld(context, second);
                context.Registrar.FailOn = 3;
                errors = service.InstallCertificate(null, CancellationToken.None);
                Check("Si falla una al renovar, también queda pendiente", errors.Count == 1 && service.GetRenewal() == ModernRenewal.Entries);
                context.Registrar.FailOn = 0;
                context.Registrar.Log.Clear();
                Check("Y se puede terminar", service.UpdatePendingEntries().Count == 0 && context.Updates() == "actualizar 3" && service.GetRenewal() == ModernRenewal.None);
            }

            var versions = ModernPackageRegistrar.ReadVersions(new[] { "ShellEd.Menu.001_1.355.1100.0_x64__t9ga3bpkcrfzr", "ShellEd.Menu.001_1.359.1143.0_x64__t9ga3bpkcrfzr",
                "ShellEd.Menu.002_rara", "ShellEd.Menu.003", "Otra_9.0.0.0_x64__abc" });
            Check("Se lee la versión de cada paquete registrado", versions.Count == 3 && versions["ShellEd.Menu.001"] == new Version(1, 359, 1143, 0)
                && versions["ShellEd.Menu.002"] == null && versions["ShellEd.Menu.003"] == null);
            RunKeptData();
        }

        /// <summary>Submenús, iconos, límites y sitio, antes y después de renovar, también si se termina en un segundo intento.</summary>
        private static void RunKeptData()
        {
            using var registry = new TestRegistry();
            using var folder = new TestFolder();
            var context = new Context(folder.Path);
            ModernMenuService service = context.Service;
            const string Preferences = @"Software\Microsoft\Windows\CurrentVersion\Explorer\ContextMenu\Preferences\ShowExtensions";
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(Preferences)) key.SetValue("Enabled", 1);
            service.InstallCertificate(null, CancellationToken.None);
            service.Save(new[]
            {
                (0, new ModernMenuNode { Title = "Limitada", Icon = "shell32.dll,3", Executable = "notepad.exe", Parameters = "\"%1\"",
                    Places = new List<string> { ModernMenuPlaces.File }, Extensions = new List<string> { ".txt", ".md" } }),
                (0, new ModernMenuNode { Title = "Submenú", Icon = "shell32.dll,4", Places = new List<string> { ModernMenuPlaces.Folder, ModernMenuPlaces.Background },
                    Children = new List<ModernMenuNode>
                    {
                        new() { Title = "Primero", Icon = "shell32.dll,5", Executable = "calc.exe" },
                        new() { Title = "Segundo", Icon = "shell32.dll,6", Executable = "cmd.exe", Parameters = "/k" }
                    } })
            });
            ModernMenuPreferences.WritePlacement(ModernPackageBuilder.GetFamilyName(1), ModernPlacement.Extensions);
            ModernMenuPreferences.WritePlacement(ModernPackageBuilder.GetFamilyName(2), ModernPlacement.MainMenu);

            bool IsKept()
            {
                var entries = service.Load(out int unreadable);
                if (unreadable > 0 || entries.Count != 2) return false;
                ModernMenuNode limited = entries[0].Node, menu = entries[1].Node;
                return limited.Title == "Limitada" && limited.Icon == "shell32.dll,3" && limited.Parameters == "\"%1\""
                    && limited.Places.SequenceEqual(new[] { "file" }) && limited.Extensions.SequenceEqual(new[] { ".txt", ".md" })
                    && menu.Title == "Submenú" && menu.Icon == "shell32.dll,4" && menu.Places.SequenceEqual(new[] { "folder", "background" })
                    && string.Join(";", menu.Children.Select(child => $"{child.Title}|{child.Icon}|{child.Executable}|{child.Parameters}"))
                        == "Primero|shell32.dll,5|calc.exe|;Segundo|shell32.dll,6|cmd.exe|/k"
                    && ModernMenuPreferences.ReadPlacement(ModernPackageBuilder.GetFamilyName(1)) == ModernPlacement.Extensions
                    && ModernMenuPreferences.ReadPlacement(ModernPackageBuilder.GetFamilyName(2)) == ModernPlacement.MainMenu;
            }

            MakeOld(context, service.FindCertificate().Thumbprint);
            string data = context.Data();
            Check("Antes de renovar están completas", IsKept());
            Check("Al renovar conservan submenús, iconos, extensiones, orden y sitio", service.InstallCertificate(null, CancellationToken.None).Count == 0
                && service.GetRenewal() == ModernRenewal.None && data == context.Data() && IsKept());

            MakeOld(context, service.FindCertificate().Thumbprint);
            context.Trust.Interrupt = true;
            Check("Si se interrumpe, también", Fails(() => service.InstallCertificate(null, CancellationToken.None)) && data == context.Data() && IsKept());
            Check("Y al terminarla", service.UpdatePendingEntries().Count == 0 && service.GetRenewal() == ModernRenewal.None && data == context.Data() && IsKept());
        }

        /// <summary>Lo que muestra «Configuración», sin abrirla: el recuadro, o el estado y, si se ve, el botón.</summary>
        private static string Describe(ModernMenuService service)
        {
            var dialog = new SettingsDialog(false, service, null);
            var button = (System.Windows.Controls.Button)dialog.FindName("InstallCertificateButton");
            var status = (System.Windows.Controls.TextBlock)dialog.FindName("CertificateStatus");
            var notice = (RenewalNotice)dialog.FindName("RenewalNotice");
            if (notice.Visibility == System.Windows.Visibility.Visible)
            {
                if (notice.Renewal == ModernRenewal.Entries && button.Visibility != System.Windows.Visibility.Visible
                    && status.Visibility == System.Windows.Visibility.Visible && status.Text.StartsWith("Certificado instalado.")) return "entradas";
                return status.Visibility == System.Windows.Visibility.Visible || button.Visibility == System.Windows.Visibility.Visible ? "repetido" : "aviso";
            }
            return status.Text + "|"
                + (button.Visibility == System.Windows.Visibility.Visible ? button.Content : "");
        }

        internal static void MakeOld(Context context, string thumbprint)
        {
            foreach (string package in Directory.GetFiles(Path.Combine(context.Storage.Reserves, thumbprint), "*.msix"))
            {
                string manifest = ReadManifest(package).Replace("ShellEd.ExplorerExtension.comhost.dll", "ShellEd.ModernMenu.comhost.dll");
                using ZipArchive archive = ZipFile.Open(package, ZipArchiveMode.Update);
                archive.GetEntry("AppxManifest.xml").Delete();
                using var writer = new StreamWriter(archive.CreateEntry("AppxManifest.xml").Open());
                writer.Write(manifest);
            }
            foreach (int slot in context.Registrar.Packages.Keys) context.Registrar.Versions[slot] = new Version(1, 0, 0, 0);
        }

        private static bool UsesComponent(Context context, int slot, string name) =>
            ReadManifest(context.Registrar.Packages[slot]).Contains($"Path=\"componente\\ShellEd.{name}.comhost.dll\"");

        internal static string ReadManifest(string package)
        {
            using ZipArchive archive = ZipFile.OpenRead(package);
            using var reader = new StreamReader(archive.GetEntry("AppxManifest.xml").Open());
            return reader.ReadToEnd();
        }

        public static void RunStorage()
        {
            using var folder = new TestFolder();
            string path = Path.Combine(folder.Path, "datos", "entrada.json");
            string[] versions = { new string('a', 20000), new string('b', 10000) };
            ModernMenuStorage.WriteAtomically(path, versions[0]);
            using var stop = new CancellationTokenSource();
            int reads = 0, broken = 0;
            Task reader = Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    Thread.Sleep(1);
                    try
                    {
                        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        using var text = new StreamReader(stream);
                        string read = text.ReadToEnd();
                        reads++;
                        if (!versions.Contains(read)) broken++;
                    }
                    catch (IOException)
                    {
                        broken++;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        broken++;
                    }
                }
            });
            for (int index = 0; index < 300; index++) ModernMenuStorage.WriteAtomically(path, versions[index % 2]);
            stop.Cancel();
            reader.Wait();
            Check($"Quien lee mientras se guarda nunca ve un archivo a medias ({reads} lecturas, {broken} fallos)", reads > 20 && broken == 0);
            Check("No quedan archivos temporales", Directory.GetFiles(Path.GetDirectoryName(path)).Length == 1);

            var node = new ModernMenuNode();
            ModernMenuScope.Assign(node, MenuEditorMode.Background, false, null);
            Check("Una entrada del fondo sale también en el Escritorio", ModernMenuScope.Matches(node, MenuEditorMode.Background, true, null)
                && ModernMenuScope.Matches(node, MenuEditorMode.Background, false, null) && !ModernMenuScope.Matches(node, MenuEditorMode.File, false, ".txt"));
            ModernMenuScope.Assign(node, MenuEditorMode.File, false, ".txt");
            Check("Una entrada de .txt no sale en otros archivos", ModernMenuScope.Matches(node, MenuEditorMode.File, false, ".TXT")
                && !ModernMenuScope.Matches(node, MenuEditorMode.File, false, ".png") && ModernMenuScope.Describe(node) == "Archivos .txt");
        }

        internal static (int, ModernMenuNode)[] New(params string[] titles) =>
            titles.Select(title => (0, new ModernMenuNode { Title = title, Executable = "notepad.exe" })).ToArray();

        internal sealed class Context
        {
            public Context(string root)
            {
                Source = Path.Combine(root, "origen");
                Directory.CreateDirectory(Source);
                File.WriteAllText(Path.Combine(Source, "componente.dll"), "versión");
                Storage = new ModernMenuStorage(Path.Combine(root, "menu"));
                Service = CreateService();
            }

            /// <summary>Otra instancia sobre lo mismo, como al volver a abrir ShellEd.</summary>
            public ModernMenuService CreateService() => new(Storage, Trust, Registrar, new ModernPackageReserve(Storage, 3), Source);

            public string Source { get; }
            public ModernMenuStorage Storage { get; }
            public FakeTrust Trust { get; } = new();
            public FakeRegistrar Registrar { get; } = new();
            public ModernMenuService Service { get; }
            public int ReserveCount => Directory.Exists(Storage.Reserves) ? Directory.GetDirectories(Storage.Reserves).Length : 0;

            public string Data() => string.Join("\n", Storage.GetUsedSlots().Select(slot => slot + Storage.ReadText(slot)));

            public string Updates() => string.Join(";", Registrar.Log.Where(line => line.StartsWith("actualizar")));

            public string Titles() => string.Join(",", Storage.Load(out _).Select(entry => $"{entry.Slot}:{entry.Node.Title}"));
        }

        internal sealed class FakeTrust : IModernCertificateTrust
        {
            public List<X509Certificate2> Items { get; } = new();
            public bool Reject { get; set; }
            public int Calls { get; set; }

            /// <summary>Se corta una vez, justo después de cambiar el certificado.</summary>
            public bool Interrupt { get; set; }

            public IList<X509Certificate2> Find() => Items.ToList();

            public void Replace(X509Certificate2 certificate, IList<string> previous)
            {
                Calls++;
                if (Reject) throw new OperationCanceledException();
                Items.RemoveAll(item => previous.Contains(item.Thumbprint));
                if (certificate != null) Items.Add(X509CertificateLoader.LoadCertificate(certificate.RawData));
                if (!Interrupt) return;
                Interrupt = false;
                throw new IOException("Interrupción provocada.");
            }
        }

        internal sealed class FakeRegistrar : IModernPackageRegistrar
        {
            public SortedDictionary<int, string> Packages { get; } = new();
            public Dictionary<int, Version> Versions { get; } = new();
            public List<string> Log { get; } = new();
            public int FailOn { get; set; }
            public bool FailRemoval { get; set; }

            public string Slots() => string.Join(",", Packages.Keys);

            public void Register(IReadOnlyDictionary<int, string> packages)
            {
                if (packages.Count == 0) return;
                Log.Add("registrar " + string.Join(",", packages.Keys.Order()));
                foreach (var (slot, package) in packages.OrderBy(item => item.Key))
                {
                    if (slot == FailOn) throw new IOException("Fallo provocado.");
                    Set(slot, package);
                }
            }

            public IList<string> Update(IReadOnlyDictionary<int, string> packages)
            {
                Log.Add("actualizar " + string.Join(",", packages.Keys.Order()));
                foreach (var (slot, package) in packages.Where(item => item.Key != FailOn)) Set(slot, package);
                return packages.Keys.Where(slot => slot == FailOn).Select(slot => $"Menú {slot:D3}: fallo provocado.").ToList();
            }

            public void Unregister(IReadOnlyCollection<int> slots)
            {
                if (FailRemoval) throw new IOException("Fallo provocado.");
                foreach (int slot in slots) Packages.Remove(slot);
            }

            public IReadOnlyDictionary<string, Version> GetRegistered() => Packages.Keys.ToDictionary(ModernPackageBuilder.GetPackageName,
                slot => Versions.GetValueOrDefault(slot, new Version(1, 0, 0, 0)));

            /// <summary>
            /// La versión se lee al registrar: la reserva se borra al renovar. Las de prueba solo tienen tres paquetes; los
            /// demás no existen y se quedan con una versión cualquiera.
            /// </summary>
            private void Set(int slot, string package)
            {
                Packages[slot] = package;
                Versions[slot] = !File.Exists(package) ? new Version(1, 0, 0, 0) : Version.Parse(System.Xml.Linq.XDocument.Parse(ReadManifest(package)).Root.Elements().First(item => item.Name.LocalName == "Identity").Attribute("Version").Value);
            }

            public void CloseComponent() => Log.Add("cerrar");
        }
    }

    /// <summary>Carpeta temporal que se borra al terminar.</summary>
    internal sealed class TestFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("shelled-").FullName;

        public void Dispose() => Directory.Delete(Path, true);
    }
}
