using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading;

namespace ShellEd
{
    /// <summary>
    /// Paquetes firmados de antemano, uno por hueco. Cada reserva está en una carpeta con la huella de su certificado, y
    /// solo sirve la del certificado en el que confía el equipo: no hace falta anotar cuál es la actual.
    /// </summary>
    internal sealed class ModernPackageReserve
    {
        private const string Unfinished = ".tmp";
        private readonly ModernMenuStorage storage;
        private readonly int count;

        public ModernPackageReserve(ModernMenuStorage storage, int count = ModernMenuSlots.Count)
        {
            this.storage = storage;
            this.count = count;
        }

        public bool Exists(string thumbprint)
        {
            return Directory.Exists(GetFolder(thumbprint)) && Enumerable.Range(1, count).All(slot => File.Exists(GetPackage(thumbprint, slot)));
        }

        public string GetPackage(string thumbprint, int slot)
        {
            return Path.Combine(GetFolder(thumbprint), ModernPackageBuilder.GetPackageName(slot) + ".msix");
        }

        /// <summary>Firma una reserva completa con un certificado nuevo y devuelve el certificado sin su clave, que se destruye.</summary>
        public X509Certificate2 Create(IProgress<double> progress, CancellationToken cancellation)
        {
            using X509Certificate2 certificate = ModernCertificate.Create();
            string folder = GetFolder(certificate.Thumbprint);
            string unfinished = folder + Unfinished;
            Directory.CreateDirectory(unfinished);
            try
            {
                // Una versión mayor que la de cualquier reserva anterior: Windows no admite dos paquetes distintos con la misma.
                TimeSpan age = DateTime.UtcNow - new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                var version = new Version(1, age.Days, age.Hours * 60 + age.Minutes, 0);
                for (int slot = 1; slot <= count; slot++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    string package = Path.Combine(unfinished, ModernPackageBuilder.GetPackageName(slot) + ".msix");
                    Retry(() => ModernPackageBuilder.Build(package, slot, version, certificate));
                    progress?.Report((double)slot / count);
                }
                Retry(() => Directory.Move(unfinished, folder));
            }
            catch
            {
                Retry(() => Directory.Delete(unfinished, true));
                throw;
            }
            return X509CertificateLoader.LoadCertificate(certificate.RawData);
        }

        /// <summary>Borra las reservas que ya no se pueden usar. Las entradas registradas no las necesitan.</summary>
        public void DeleteExcept(IEnumerable<string> thumbprints)
        {
            if (!Directory.Exists(storage.Reserves)) return;
            var kept = new HashSet<string>(thumbprints, StringComparer.OrdinalIgnoreCase);
            foreach (string folder in Directory.GetDirectories(storage.Reserves).Where(folder => !kept.Contains(Path.GetFileName(folder))))
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>Repite la operación si otro programa, como un antivirus, está leyendo un archivo recién creado.</summary>
        private static void Retry(Action action)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    action();
                    return;
                }
                catch (Exception error) when (attempt < 20 && error is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(100);
                }
            }
        }

        private string GetFolder(string thumbprint) => Path.Combine(storage.Reserves, thumbprint);
    }
}
