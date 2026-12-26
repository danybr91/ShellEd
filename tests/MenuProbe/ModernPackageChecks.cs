using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Certificado, firma y registro, con un almacén en memoria y sin instalar nada en el equipo.</summary>
    internal static class ModernPackageChecks
    {
        [DllImport("crypt32.dll", SetLastError = true)]
        private static extern IntPtr CertOpenStore(IntPtr provider, uint encoding, IntPtr key, uint flags, IntPtr data);

        public static void RunCertificate()
        {
            using X509Certificate2 first = ModernCertificate.Create();
            using X509Certificate2 second = ModernCertificate.Create();
            Check("Dura 10 años", first.NotAfter > DateTime.Now.AddYears(10).AddDays(-2) && first.NotAfter < DateTime.Now.AddYears(10).AddDays(2));
            Check("Se reconoce como propio, también sin la clave", ModernCertificate.IsOwn(first) && ModernCertificate.IsOwn(Public(first)));
            using (RSACng key = first.GetRSAPrivateKey() as RSACng)
            {
                Check("La clave no se guarda en el equipo", key != null && key.Key.IsEphemeral);
            }

            using X509Certificate2 authority = CreateOther(ModernCertificate.Subject, true);
            using X509Certificate2 stranger = CreateOther("CN=Otra empresa", false);
            using X509Certificate2 general = CreateOther(ModernCertificate.Subject, false);
            Check("No se acepta uno que pueda avalar a otros", !ModernCertificate.IsOwn(authority));
            Check("No se acepta uno de otro nombre ni con otros usos", !ModernCertificate.IsOwn(stranger) && !ModernCertificate.IsOwn(general));

            using X509Store store = CreateStore();
            store.Add(Public(stranger));
            string[] Prepare(X509Certificate2 certificate, params string[] previous) =>
                ModernCertificateTrust.CreateArguments(certificate, previous).Split(' ');
            string Thumbprints() => string.Join(",", store.Certificates.Select(item => item.Thumbprint).Order());
            string Expect(params X509Certificate2[] items) => string.Join(",", items.Select(item => item.Thumbprint).Order());

            ModernCertificateTrust.Apply(store, Prepare(first));
            Check("Se instala sin su clave", Thumbprints() == Expect(stranger, first) && !store.Certificates.Any(item => item.HasPrivateKey));
            ModernCertificateTrust.Apply(store, Prepare(second, first.Thumbprint));
            Check("Al renovar queda solo el nuevo", Thumbprints() == Expect(stranger, second));
            Check("No se quita un certificado ajeno aunque se pida",
                Fails(() => ModernCertificateTrust.Apply(store, Prepare(null, stranger.Thumbprint))) && Thumbprints() == Expect(stranger, second));
            Check("No se instala uno que no sea de ShellEd",
                Fails(() => ModernCertificateTrust.Apply(store, Prepare(authority, second.Thumbprint))) && Thumbprints() == Expect(stranger, second));
            Check("Si el anterior no está, no cambia nada",
                Fails(() => ModernCertificateTrust.Apply(store, Prepare(first, first.Thumbprint))) && Thumbprints() == Expect(stranger, second));
            Check("Una orden incompleta no cambia nada",
                Fails(() => ModernCertificateTrust.Apply(store, new[] { ModernCertificateTrust.Argument })) && Thumbprints() == Expect(stranger, second));
            ModernCertificateTrust.Apply(store, Prepare(null, second.Thumbprint));
            Check("Se puede quitar sin tocar los demás", Thumbprints() == Expect(stranger));
        }

        /// <summary>Imita un antivirus: abre cada paquete en cuanto aparece y lo retiene un momento.</summary>
        private sealed class Scanner : IDisposable
        {
            private readonly Thread thread;
            private volatile bool stopped;

            public Scanner(string folder)
            {
                thread = new Thread(() =>
                {
                    var seen = new HashSet<string>();
                    while (!stopped)
                    {
                        foreach (string file in Directory.GetFiles(folder, "*.msix", SearchOption.AllDirectories).Where(file => !seen.Contains(file)))
                        {
                            try
                            {
                                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                                if (!file.Contains(".tmp")) continue;
                                seen.Add(file);
                                Count++;
                                Thread.Sleep(150);
                            }
                            catch (IOException)
                            {
                                // ShellEd lo está escribiendo.
                            }
                        }
                    }
                });
                thread.Start();
            }

            public int Count { get; private set; }

            public void Dispose()
            {
                stopped = true;
                thread.Join();
            }
        }

        public static void RunReserve()
        {
            using var folder = new TestFolder();
            var storage = new ModernMenuStorage(folder.Path);
            var reserve = new ModernPackageReserve(storage);
            string[] keysBefore = KeyFiles();
            var steps = new List<double>();
            var clock = Stopwatch.StartNew();
            using X509Certificate2 certificate = reserve.Create(new Steps(steps), CancellationToken.None);
            Console.WriteLine($"     {ModernMenuSlots.Count} paquetes firmados en {clock.Elapsed.TotalSeconds:0.0} s, "
                + $"{Directory.GetFiles(storage.Reserves, "*.msix", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length) / 1024} KB");
            Check("La reserva está completa", reserve.Exists(certificate.Thumbprint) && steps.Count == ModernMenuSlots.Count && steps[^1] == 1);
            Check("El certificado devuelto ya no tiene clave", !certificate.HasPrivateKey);
            Check("No queda ningún archivo de clave", KeyFiles().Except(keysBefore).Count() == 0);

            foreach (int slot in new[] { 1, ModernMenuSlots.Count })
            {
                using ZipArchive package = ZipFile.OpenRead(reserve.GetPackage(certificate.Thumbprint, slot));
                using var reader = new StreamReader(package.GetEntry("AppxManifest.xml").Open());
                string manifest = reader.ReadToEnd();
                Check($"El paquete {slot} tiene su identidad y su clase, y está firmado", package.GetEntry("AppxSignature.p7x") != null
                    && manifest.Contains($"Name=\"ShellEd.Menu.{slot:D3}\"")
                    && manifest.Contains(ModernMenuSlots.GetClassId(slot).ToString("D"), StringComparison.OrdinalIgnoreCase));
            }

            // Windows rechaza el paquete porque nadie confía en el certificado, pero la firma tiene que ser correcta.
            string script = """
                $s = Get-AuthenticodeSignature -LiteralPath $env:PAQUETE
                "$($s.Status) $($s.SignerCertificate.Thumbprint)"
                """;
            string Signature(string path) => WindowsPowerShell.RunAsync(script, CancellationToken.None,
                new Dictionary<string, string> { ["PAQUETE"] = path }).GetAwaiter().GetResult().Trim();
            string sample = reserve.GetPackage(certificate.Thumbprint, 7);
            string signature = Signature(sample);
            Check($"La firma es de este certificado ({signature.Split(' ')[0]})",
                signature.EndsWith(certificate.Thumbprint) && !signature.StartsWith("HashMismatch") && !signature.StartsWith("NotSigned"));
            string altered = Path.Combine(folder.Path, "alterado.msix");
            byte[] bytes = File.ReadAllBytes(sample);
            bytes[60] ^= 1;
            File.WriteAllBytes(altered, bytes);
            Check($"Un paquete alterado se detecta ({Signature(altered).Split(' ')[0]})", Signature(altered).Split(' ')[0] != signature.Split(' ')[0]);

            using (var scanner = new Scanner(storage.Reserves))
            {
                bool finished = !Fails(() => new ModernPackageReserve(storage, 12).Create(null, CancellationToken.None).Dispose());
                Check($"La reserva se completa aunque un antivirus retenga los archivos nuevos ({scanner.Count} retenidos)", finished && scanner.Count > 0);
            }
            reserve.DeleteExcept(new[] { certificate.Thumbprint });

            using var cancelled = new CancellationTokenSource();
            Check("Al cancelar no queda una reserva a medias", Fails(() => reserve.Create(new Cancel(cancelled), cancelled.Token))
                && Directory.GetDirectories(storage.Reserves).Length == 1);
            reserve.DeleteExcept(Array.Empty<string>());
            Check("Las reservas sin certificado se borran", Directory.GetDirectories(storage.Reserves).Length == 0);
        }

        /// <summary>Pide a Windows que registre un paquete en el que no confía: tiene que rechazarlo sin dejar nada.</summary>
        public static void RunRejected()
        {
            using var folder = new TestFolder();
            var storage = new ModernMenuStorage(folder.Path);
            var registrar = new ModernPackageRegistrar(storage);
            // Los huecos más altos: los primeros pueden ser entradas reales de este equipo.
            const int slot = ModernMenuSlots.Maximum;
            const string count = "@(Get-AppxPackage -Name 'ShellEd.Menu.*').Count";
            string before = WindowsPowerShell.RunAsync(count, CancellationToken.None).GetAwaiter().GetResult().Trim();
            string package = Path.Combine(folder.Path, "prueba.msix");
            using (X509Certificate2 certificate = ModernCertificate.Create()) ModernPackageBuilder.Build(package, slot, new Version(1, 0, 0, 0), certificate);
            var packages = new Dictionary<int, string> { [slot] = package };
            string message = null;
            try
            {
                registrar.Register(packages);
            }
            catch (InvalidOperationException error)
            {
                message = error.Message;
            }
            Check("Windows rechaza un paquete sin el certificado instalado, con un mensaje claro: " + message, message?.Contains("no confía") == true);
            IList<string> errors = registrar.Update(packages);
            Check("Al actualizar, el error dice de qué hueco es: " + errors.FirstOrDefault(), errors.Count == 1 && errors[0].StartsWith("Menú 200: "));
            var clock = Stopwatch.StartNew();
            registrar.Unregister(new[] { slot - 1, slot });
            Check($"Quitar un paquete que no está no falla ({clock.ElapsedMilliseconds} ms)", true);
            string left = WindowsPowerShell.RunAsync(count, CancellationToken.None).GetAwaiter().GetResult().Trim();
            Check($"Los paquetes registrados siguen siendo los mismos ({left})", left == before);
        }

        internal static bool Fails(Action action)
        {
            try
            {
                action();
                return false;
            }
            catch (Exception)
            {
                return true;
            }
        }

        private static X509Store CreateStore()
        {
            const int Memory = 2;
            return new X509Store(CertOpenStore(new IntPtr(Memory), 0, IntPtr.Zero, 0, IntPtr.Zero));
        }

        private static X509Certificate2 Public(X509Certificate2 certificate) => X509CertificateLoader.LoadCertificate(certificate.RawData);

        private static X509Certificate2 CreateOther(string subject, bool authority)
        {
            using RSA key = RSA.Create(2048);
            var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            if (authority)
            {
                request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
                request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
                request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.3") }, true));
            }
            return request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        }

        private static string[] KeyFiles()
        {
            string crypto = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Crypto");
            return Directory.Exists(crypto) ? Directory.GetFiles(crypto, "*", SearchOption.AllDirectories) : Array.Empty<string>();
        }

        private sealed class Steps(List<double> steps) : IProgress<double>
        {
            public void Report(double value) => steps.Add(value);
        }

        private sealed class Cancel(CancellationTokenSource source) : IProgress<double>
        {
            public void Report(double value) => source.Cancel();
        }
    }
}
