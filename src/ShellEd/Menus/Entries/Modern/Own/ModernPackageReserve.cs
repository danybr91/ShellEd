using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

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

        /// <summary>Indica si la reserva está completa y sus paquetes usan el componente de esta versión de ShellEd.</summary>
        public bool Exists(string thumbprint)
        {
            return IsComplete(thumbprint) && UsesCurrentComponent(GetPackage(thumbprint, 1));
        }

        /// <summary>Indica si está completa, pero la firmó una versión de ShellEd con otro componente.</summary>
        public bool IsOutdated(string thumbprint)
        {
            return IsComplete(thumbprint) && !UsesCurrentComponent(GetPackage(thumbprint, 1));
        }

        private bool IsComplete(string thumbprint)
        {
            return Directory.Exists(GetFolder(thumbprint)) && Enumerable.Range(1, count).All(slot => File.Exists(GetPackage(thumbprint, slot)));
        }

        /// <summary>Versión de sus paquetes, o null si no se puede leer.</summary>
        public Version GetVersion(string thumbprint)
        {
            try
            {
                XElement package = XDocument.Parse(ReadManifest(GetPackage(thumbprint, 1))).Root;
                return Version.TryParse((string)package.Element(package.Name.Namespace + "Identity")?.Attribute("Version"), out Version version) ? version : null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or XmlException)
            {
                return null;
            }
        }

        private static string ReadManifest(string package)
        {
            using ZipArchive archive = ZipFile.OpenRead(package);
            using var reader = new StreamReader(archive.GetEntry("AppxManifest.xml")?.Open() ?? Stream.Null);
            return reader.ReadToEnd();
        }

        /// <summary>Todos los paquetes de una reserva se firman a la vez, así que basta con mirar uno.</summary>
        private static bool UsesCurrentComponent(string package)
        {
            try
            {
                return ReadManifest(package).Contains($"Path=\"{ModernPackageBuilder.ComponentPath}\"", StringComparison.OrdinalIgnoreCase);
            }
            catch (InvalidDataException)
            {
                return false;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Otro programa lo tiene abierto: no es motivo para pedir que se renueve el certificado.
                return true;
            }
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
