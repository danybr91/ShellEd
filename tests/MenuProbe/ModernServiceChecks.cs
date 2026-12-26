using System;
using System.Collections.Generic;
using System.IO;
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

        private static (int, ModernMenuNode)[] New(params string[] titles) =>
            titles.Select(title => (0, new ModernMenuNode { Title = title, Executable = "notepad.exe" })).ToArray();

        internal sealed class Context
        {
            public Context(string root)
            {
                Source = Path.Combine(root, "origen");
                Directory.CreateDirectory(Source);
                File.WriteAllText(Path.Combine(Source, "componente.dll"), "versión");
                Storage = new ModernMenuStorage(Path.Combine(root, "menu"));
                Service = new ModernMenuService(Storage, Trust, Registrar, new ModernPackageReserve(Storage, 3), Source);
            }

            public string Source { get; }
            public ModernMenuStorage Storage { get; }
            public FakeTrust Trust { get; } = new();
            public FakeRegistrar Registrar { get; } = new();
            public ModernMenuService Service { get; }
            public int ReserveCount => Directory.Exists(Storage.Reserves) ? Directory.GetDirectories(Storage.Reserves).Length : 0;

            public string Titles() => string.Join(",", Storage.Load(out _).Select(entry => $"{entry.Slot}:{entry.Node.Title}"));
        }

        internal sealed class FakeTrust : IModernCertificateTrust
        {
            public List<X509Certificate2> Items { get; } = new();
            public bool Reject { get; set; }
            public int Calls { get; set; }

            public IList<X509Certificate2> Find() => Items.ToList();

            public void Replace(X509Certificate2 certificate, IList<string> previous)
            {
                Calls++;
                if (Reject) throw new OperationCanceledException();
                Items.RemoveAll(item => previous.Contains(item.Thumbprint));
                if (certificate != null) Items.Add(X509CertificateLoader.LoadCertificate(certificate.RawData));
            }
        }

        internal sealed class FakeRegistrar : IModernPackageRegistrar
        {
            public SortedDictionary<int, string> Packages { get; } = new();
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
                    Packages[slot] = package;
                }
            }

            public IList<string> Update(IReadOnlyDictionary<int, string> packages)
            {
                Log.Add("actualizar " + string.Join(",", packages.Keys.Order()));
                foreach (var (slot, package) in packages.Where(item => item.Key != FailOn)) Packages[slot] = package;
                return packages.Keys.Where(slot => slot == FailOn).Select(slot => $"Menú {slot:D3}: fallo provocado.").ToList();
            }

            public void Unregister(IReadOnlyCollection<int> slots)
            {
                if (FailRemoval) throw new IOException("Fallo provocado.");
                foreach (int slot in slots) Packages.Remove(slot);
            }

            public IReadOnlyCollection<string> GetRegistered() => Packages.Keys.Select(ModernPackageBuilder.GetPackageName).ToList();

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
