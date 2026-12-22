using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;

namespace ShellEd
{
    internal interface IModernCertificateTrust
    {
        /// <summary>Certificados de ShellEd en los que confía el equipo.</summary>
        IList<X509Certificate2> Find();

        /// <summary>
        /// Añade el certificado nuevo, si lo hay, y quita los anteriores, en una sola operación.
        /// Produce <see cref="OperationCanceledException"/> si se rechaza el permiso de administrador.
        /// </summary>
        void Replace(X509Certificate2 certificate, IList<string> previous);
    }

    /// <summary>
    /// Confianza en el certificado de ShellEd, en «Personas de confianza» del equipo. Solo este cambio necesita permiso
    /// de administrador, y se limita a certificados de ShellEd indicados por su huella exacta.
    /// </summary>
    internal sealed class ModernCertificateTrust : IModernCertificateTrust
    {
        public const string Argument = "--certificado";
        private const string None = "-";
        private const int CancelledByUser = 1223;

        public IList<X509Certificate2> Find()
        {
            using var store = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadOnly);
            return store.Certificates.Where(ModernCertificate.IsOwn).ToList();
        }

        public void Replace(X509Certificate2 certificate, IList<string> previous)
        {
            if (certificate == null && previous.Count == 0) return;

            // El certificado va en la propia orden: un archivo intermedio se podría cambiar antes de leerlo.
            var start = new ProcessStartInfo(Path.ChangeExtension(typeof(ModernCertificateTrust).Assembly.Location, ".exe"))
            {
                Arguments = CreateArguments(certificate, previous),
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            try
            {
                using Process process = Process.Start(start) ?? throw new InvalidOperationException("No se pudo iniciar ShellEd como administrador.");
                process.WaitForExit();
            }
            catch (Win32Exception error) when (error.NativeErrorCode == CancelledByUser)
            {
                throw new OperationCanceledException("Se ha rechazado el permiso de administrador.", error);
            }

            // Lo que cuenta es cómo ha quedado el almacén, no lo que diga el otro proceso.
            var trusted = Find().Select(item => item.Thumbprint).ToList();
            if ((certificate != null && !trusted.Contains(certificate.Thumbprint)) || previous.Any(trusted.Contains))
            {
                throw new InvalidOperationException("Windows no ha aceptado el cambio del certificado.");
            }
        }

        internal static string CreateArguments(X509Certificate2 certificate, IEnumerable<string> previous)
        {
            string data = certificate == null ? None : Convert.ToBase64String(certificate.RawData);
            return string.Join(" ", new[] { Argument, data }.Concat(previous));
        }

        /// <summary>Parte que se ejecuta como administrador, en un proceso aparte y sin ventana.</summary>
        public static int RunElevated(string[] arguments)
        {
            try
            {
                using var store = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine);
                store.Open(OpenFlags.ReadWrite);
                Apply(store, arguments);
                return 0;
            }
            catch (Exception)
            {
                // ShellEd comprueba después cómo ha quedado el almacén y muestra el error.
                return 1;
            }
        }

        internal static void Apply(X509Store store, string[] arguments)
        {
            if (arguments.Length < 2 || arguments[0] != Argument) throw new ArgumentException("Faltan datos del certificado.");
            Apply(store, arguments[1] == None ? null : Convert.FromBase64String(arguments[1]), arguments.Skip(2).ToList());
        }

        /// <summary>Hace el cambio completo o deja el almacén como estaba.</summary>
        internal static void Apply(X509Store store, byte[] certificate, IList<string> previous)
        {
            var old = new List<X509Certificate2>();
            foreach (string thumbprint in previous)
            {
                X509Certificate2 found = store.Certificates.SingleOrDefault(item => item.Thumbprint == thumbprint)
                    ?? throw new InvalidOperationException("No se encuentra el certificado anterior.");
                if (!ModernCertificate.IsOwn(found)) throw new InvalidOperationException("El certificado anterior no es de ShellEd.");
                old.Add(found);
            }

            X509Certificate2 added = null;
            if (certificate != null)
            {
                added = X509CertificateLoader.LoadCertificate(certificate);
                if (!ModernCertificate.IsOwn(added) || !ModernCertificate.IsValidNow(added))
                {
                    throw new InvalidOperationException("El certificado nuevo no es de ShellEd.");
                }
                if (Contains(store, added)) throw new InvalidOperationException("El certificado nuevo ya estaba instalado.");
            }

            try
            {
                if (added != null)
                {
                    store.Add(added);
                    if (!Contains(store, added)) throw new InvalidOperationException("No se pudo añadir el certificado.");
                }
                foreach (X509Certificate2 item in old)
                {
                    store.Remove(item);
                    if (Contains(store, item)) throw new InvalidOperationException("No se pudo quitar el certificado anterior.");
                }
            }
            catch
            {
                foreach (X509Certificate2 item in old.Where(item => !Contains(store, item))) store.Add(item);
                if (added != null) store.Remove(added);
                throw;
            }
        }

        private static bool Contains(X509Store store, X509Certificate2 certificate)
        {
            return store.Certificates.Any(item => item.Thumbprint == certificate.Thumbprint);
        }
    }
}
