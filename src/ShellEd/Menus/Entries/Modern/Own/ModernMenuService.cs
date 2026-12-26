using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading;

namespace ShellEd
{
    internal enum ModernCertificateState
    {
        Missing,
        Valid,
        NearExpiry
    }

    /// <summary>Lo que falta para que el menú moderno use los paquetes de esta versión de ShellEd.</summary>
    internal enum ModernRenewal
    {
        None,

        /// <summary>El certificado y su reserva son de una versión anterior.</summary>
        Certificate,

        /// <summary>El certificado ya es el actual, pero alguna entrada sigue con un paquete anterior.</summary>
        Entries
    }

    /// <summary>Crea, guarda y quita las entradas propias del menú moderno, y gestiona el certificado que necesitan.</summary>
    internal sealed class ModernMenuService
    {
        public static readonly string FullMessage = $"No quedan huecos: el menú moderno admite {ModernMenuSlots.Count} entradas como máximo. "
            + "Quita alguna para añadir otra. Un submenú ocupa un solo hueco, con todos sus comandos.";
        private const int RenewalDays = 180;
        private readonly ModernMenuStorage storage;
        private readonly IModernCertificateTrust trust;
        private readonly IModernPackageRegistrar registrar;
        private readonly ModernPackageReserve reserve;
        private readonly string componentSource;
        private readonly Lock sync = new();

        public ModernMenuService()
        {
            storage = new ModernMenuStorage();
            trust = new ModernCertificateTrust();
            registrar = new ModernPackageRegistrar(storage);
            reserve = new ModernPackageReserve(storage);
            componentSource = Path.Combine(AppContext.BaseDirectory, "componente");
        }

        internal ModernMenuService(ModernMenuStorage storage, IModernCertificateTrust trust, IModernPackageRegistrar registrar,
            ModernPackageReserve reserve, string componentSource)
        {
            this.storage = storage;
            this.trust = trust;
            this.registrar = registrar;
            this.reserve = reserve;
            this.componentSource = componentSource;
        }

        /// <summary>Certificado con el que se pueden agregar entradas, o null si falta.</summary>
        public X509Certificate2 FindCertificate()
        {
            return trust.Find().Where(ModernCertificate.IsValidNow).OrderByDescending(item => item.NotAfter)
                .FirstOrDefault(item => reserve.Exists(item.Thumbprint));
        }

        public ModernCertificateState GetCertificateState()
        {
            X509Certificate2 certificate = FindCertificate();
            if (certificate == null) return ModernCertificateState.Missing;
            return certificate.NotAfter < DateTime.Now.AddDays(RenewalDays) ? ModernCertificateState.NearExpiry : ModernCertificateState.Valid;
        }

        /// <summary>Las entradas quedan pendientes si la renovación se interrumpió o Windows no pudo actualizarlas.</summary>
        public ModernRenewal GetRenewal()
        {
            X509Certificate2 certificate = FindCertificate();
            if (certificate != null) return FindPending(certificate.Thumbprint).Count > 0 ? ModernRenewal.Entries : ModernRenewal.None;
            return trust.Find().Any(item => reserve.IsOutdated(item.Thumbprint)) ? ModernRenewal.Certificate : ModernRenewal.None;
        }

        /// <summary>Indica si queda en el equipo algún certificado de ShellEd, aunque ya no sirva.</summary>
        public bool HasAnyCertificate() => trust.Find().Count > 0;

        /// <summary>
        /// Instala el certificado, o lo renueva: firma la reserva nueva y después, con un solo permiso de administrador,
        /// sustituye el anterior. Si se rechaza el permiso o algo falla, todo queda como estaba. Después pasa las entradas
        /// que ya había a los paquetes nuevos; devuelve los errores de las que no se pudo, que siguen con el anterior.
        /// </summary>
        public IList<string> InstallCertificate(IProgress<double> progress, CancellationToken cancellation)
        {
            using var _ = sync.EnterScope();
            using X509Certificate2 certificate = reserve.Create(progress, cancellation);
            try
            {
                cancellation.ThrowIfCancellationRequested();
                trust.Replace(certificate, trust.Find().Select(item => item.Thumbprint).ToList());
            }
            finally
            {
                DeleteUnusedReserves();
            }
            return UpdatePackages(FindPackages(certificate.Thumbprint));
        }

        /// <summary>Termina de actualizar las entradas pendientes con la reserva que ya hay, sin cambiar el certificado.</summary>
        public IList<string> UpdatePendingEntries()
        {
            using var _ = sync.EnterScope();
            X509Certificate2 certificate = FindCertificate();
            return certificate == null ? Array.Empty<string>() : UpdatePackages(FindPending(certificate.Thumbprint));
        }

        /// <summary>Paquetes de la reserva para los huecos ocupados.</summary>
        private Dictionary<int, string> FindPackages(string thumbprint)
        {
            // Un hueco de una reserva mayor que la de ahora no tiene paquete nuevo y sigue con el suyo.
            return storage.GetUsedSlots().ToDictionary(slot => slot, slot => reserve.GetPackage(thumbprint, slot))
                .Where(item => File.Exists(item.Value)).ToDictionary();
        }

        /// <summary>Solo los de las entradas que Windows tiene registradas con una versión anterior a la de la reserva.</summary>
        private Dictionary<int, string> FindPending(string thumbprint)
        {
            Version current = reserve.GetVersion(thumbprint);
            IReadOnlyDictionary<string, Version> registered = registrar.GetRegistered();
            return FindPackages(thumbprint).Where(item => registered != null && registered.TryGetValue(ModernPackageBuilder.GetPackageName(item.Key), out Version version)
                && version != null && version < current).ToDictionary();
        }

        /// <summary>Solo cambia los paquetes: los datos de las entradas no se tocan.</summary>
        private IList<string> UpdatePackages(Dictionary<int, string> packages)
        {
            if (packages.Count == 0) return Array.Empty<string>();
            try
            {
                DeployComponent();
                return registrar.Update(packages);
            }
            catch (Exception error)
            {
                return new[] { error.Message };
            }
        }

        /// <summary>Quita el certificado. Las entradas ya instaladas siguen funcionando, pero no se pueden agregar otras.</summary>
        public void RemoveCertificate()
        {
            using var _ = sync.EnterScope();
            trust.Replace(null, trust.Find().Select(item => item.Thumbprint).ToList());
            DeleteUnusedReserves();
        }

        /// <summary>Huecos ocupados, incluidos los de entradas que no se pueden leer.</summary>
        public int GetUsedCount() => storage.GetUsedSlots().Count;

        public IList<(int Slot, ModernMenuNode Node)> Load(out int unreadable) => storage.Load(out unreadable);

        internal const string ChangedMessage = "Las entradas del menú moderno han cambiado fuera de ShellEd. Pulsa «Refrescar» para volver a leerlas.";

        /// <summary>
        /// Deja en el menú exactamente estas entradas y en este orden; el hueco 0 indica una entrada nueva. Editar u
        /// ordenar solo cambia los datos. Si no se puede agregar una, se deshace todo; si no se puede quitar alguna,
        /// se conserva y se devuelve su error.
        /// </summary>
        /// <param name="removedChildren">Comandos quitados de sus submenús, para conservar una copia.</param>
        public ModernSaveResult Save(IReadOnlyList<(int Slot, ModernMenuNode Node)> entries, IReadOnlyList<ModernMenuNode> removedChildren = null)
        {
            using var scope = sync.EnterScope();
            var loaded = storage.Load(out _).ToDictionary(item => item.Slot, item => item.Node);
            var used = storage.GetUsedSlots();
            var kept = entries.Where(entry => entry.Slot > 0).Select(entry => entry.Slot).ToHashSet();
            if (!kept.IsSubsetOf(loaded.Keys)) throw new InvalidOperationException(ChangedMessage);

            // Una entrada con el archivo dañado no se muestra, así que tampoco se puede haber quitado.
            var removed = loaded.Keys.Where(slot => !kept.Contains(slot)).ToList();
            int newCount = entries.Count(entry => entry.Slot == 0);
            var added = new List<int>();
            var reused = new List<int>();
            X509Certificate2 certificate = null;
            if (newCount > 0)
            {
                certificate = FindCertificate() ?? throw new InvalidOperationException(
                    "Para agregar entradas al menú moderno hace falta el certificado de ShellEd. Puedes instalarlo desde «Configuración».");
                // Puede haber entradas de una reserva anterior en huecos que ya no existen: también cuentan.
                int free = Math.Max(0, ModernMenuSlots.Count - used.Count);
                added = Enumerable.Range(1, ModernMenuSlots.Count).Except(used).Take(Math.Min(newCount, free)).ToList();
                // Si no quedan, sirven los de las entradas que se quitan a la vez, que conservan su paquete.
                reused = removed.Take(newCount - added.Count).ToList();
                if (added.Count + reused.Count < newCount) throw new InvalidOperationException(FullMessage);
                removed = removed.Except(reused).ToList();
            }

            // El orden del menú es el de los huecos: se reparten los datos entre los que quedan en uso.
            var slots = kept.Concat(added).Concat(reused).OrderBy(slot => slot).ToList();
            var texts = slots.Zip(entries, (slot, entry) => (Slot: slot, Text: entry.Node.ToJson())).ToList();
            var previous = slots.ToDictionary(slot => slot, storage.ReadText);
            var result = new ModernSaveResult(slots);
            try
            {
                foreach (int slot in reused) result.Removed[slot] = AddRemoved(slot, loaded[slot]);
                foreach (ModernMenuNode child in removedChildren ?? Array.Empty<ModernMenuNode>()) result.Copies.Add(RemovedModernEntryStore.Add(storage, child));
                if (added.Count > 0) DeployComponent();
                foreach (var (slot, text) in texts.Where(item => item.Text != previous[item.Slot])) storage.WriteText(slot, text);
                registrar.Register(added.ToDictionary(slot => slot, slot => reserve.GetPackage(certificate.Thumbprint, slot)));
            }
            catch
            {
                Undo(added, previous);
                foreach (string id in result.Removed.Values.Concat(result.Copies)) RemovedModernEntryStore.Delete(storage, id);
                throw;
            }

            foreach (int slot in removed)
            {
                try
                {
                    result.Removed[slot] = RemoveEntry(slot, loaded[slot]);
                }
                catch (Exception error)
                {
                    result.Errors[slot] = error.Message;
                }
            }
            return result;
        }

        /// <summary>Entradas de todos los menús modernos, también las que Windows ya no tiene o no se pueden leer.</summary>
        public IList<AddedEntry> FindAdded()
        {
            using var _ = sync.EnterScope();
            IReadOnlyDictionary<string, Version> packages = registrar.GetRegistered();
            var loaded = storage.Load(out int _);
            return loaded.Select(item => AddedEntry.FromNode(item.Node, item.Slot,
                    packages?.ContainsKey(ModernPackageBuilder.GetPackageName(item.Slot)) == false ? AddedEntryState.NoPackage : AddedEntryState.Present))
                .Concat(storage.GetUsedSlots().Except(loaded.Select(item => item.Slot)).Select(AddedEntry.FromDamagedSlot)).ToList();
        }

        /// <summary>Quita una entrada de cualquier menú y conserva una copia en «Entradas quitadas».</summary>
        public void Remove(AddedEntry entry)
        {
            var entries = storage.Load(out int _);
            var matches = entries.Where(item => AddedEntry.GetIdentity(item.Node) == entry.Identity).OrderByDescending(item => item.Slot == entry.Slot).ToList();
            if (matches.Count == 0) throw new InvalidOperationException("Ha cambiado o ya no está.");
            ModernSaveResult result = Save(entries.Where(item => item.Slot != matches[0].Slot).ToList());
            if (result.Errors.Count > 0) throw new InvalidOperationException(result.Errors.Values.First());
        }

        public IList<RemovedMenuEntry> LoadRemoved() => RemovedModernEntryStore.Load(storage);

        public ModernMenuNode ReadRemoved(string id) => RemovedModernEntryStore.Read(storage, id);

        /// <summary>Elimina una copia para siempre. Solo es un archivo: el paquete y el hueco se liberaron al quitar la entrada.</summary>
        public void ForgetRemoved(string id) => RemovedModernEntryStore.Delete(storage, id);

        /// <summary>Borra la copia de una entrada quitada que ha vuelto al menú.</summary>
        public void DeleteRemoved(string id)
        {
            try
            {
                RemovedModernEntryStore.Delete(storage, id);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // La entrada ya está guardada: solo queda una copia de más.
            }
        }

        /// <summary>Actualiza el componente instalado si esta versión de ShellEd trae otro.</summary>
        public void UpdateComponent()
        {
            using var _ = sync.EnterScope();
            if (Directory.Exists(storage.Component)) DeployComponent();
        }

        private string AddRemoved(int slot, ModernMenuNode node)
        {
            ModernPlacement placement = ModernMenuPreferences.ReadPlacement(ModernPackageBuilder.GetFamilyName(slot));
            if (placement != ModernPlacement.Unknown) node.InMainMenu = placement == ModernPlacement.MainMenu;
            return RemovedModernEntryStore.Add(storage, node);
        }

        /// <summary>Devuelve el identificador de la copia que conserva.</summary>
        private string RemoveEntry(int slot, ModernMenuNode node)
        {
            string id = AddRemoved(slot, node);
            try
            {
                registrar.Unregister(new[] { slot });
                storage.WriteText(slot, null);
                return id;
            }
            catch
            {
                RemovedModernEntryStore.Delete(storage, id);
                throw;
            }
        }

        private void Undo(IReadOnlyCollection<int> added, IReadOnlyDictionary<int, string> previous)
        {
            try
            {
                registrar.Unregister(added);
            }
            catch (Exception)
            {
                // Sin datos, el componente mantiene oculta la entrada aunque su paquete siga registrado.
            }
            foreach (var (slot, text) in previous) storage.WriteText(slot, text);
        }

        private void DeleteUnusedReserves()
        {
            try
            {
                reserve.DeleteExcept(trust.Find().Select(item => item.Thumbprint));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Solo ocupan espacio: se volverá a intentar la próxima vez.
            }
        }

        /// <summary>Windows no usa el icono de dentro del paquete, sino el que está junto al componente.</summary>
        private void DeployLogo()
        {
            string path = Path.Combine(storage.Root, ModernPackageBuilder.LogoName);
            byte[] logo = ModernPackageBuilder.ReadLogo();
            try
            {
                if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(logo)) return;
                Directory.CreateDirectory(storage.Root);
                File.WriteAllBytes(path, logo);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Windows puede estar leyéndolo. Sin él las entradas funcionan igual: se intentará la próxima vez.
            }
        }

        private void DeployComponent()
        {
            DeployLogo();
            // El paquete tiene que nombrar un programa, aunque Windows nunca lo abre: se usa el de ShellEd.
            var files = Directory.GetFiles(componentSource)
                .Concat(new[] { Path.Combine(AppContext.BaseDirectory, "ShellEd.exe") }.Where(File.Exists))
                .Select(source => (Source: source, Target: Path.Combine(storage.Component, Path.GetFileName(source))))
                .Where(file => !HasSameContent(file.Source, file.Target)).ToList();
            if (files.Count == 0) return;

            Directory.CreateDirectory(storage.Component);
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    registrar.CloseComponent();
                    foreach (var (source, target) in files) File.Copy(source, target, true);
                    return;
                }
                catch (Exception error) when (attempt < 5 && error is IOException or UnauthorizedAccessException)
                {
                    // Windows puede haber vuelto a cargarlo entre medias.
                    Thread.Sleep(200);
                }
            }
        }

        private static bool HasSameContent(string first, string second)
        {
            return File.Exists(second) && File.ReadAllBytes(first).AsSpan().SequenceEqual(File.ReadAllBytes(second));
        }
    }
}
