using System;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ShellEd
{
    /// <summary>
    /// Certificado con el que ShellEd firma los paquetes de este equipo. Su clave solo existe en memoria mientras se
    /// firma la reserva: después nadie, tampoco ShellEd, puede firmar nada más con él.
    /// </summary>
    internal static class ModernCertificate
    {
        /// <summary>No puede cambiar: Windows identifica los paquetes por este nombre.</summary>
        public const string Subject = "CN=ShellEd Menu Moderno";
        public const int Years = 10;
        private const string CodeSigning = "1.3.6.1.5.5.7.3.3";

        /// <summary>Crea el certificado con su clave sin guardar. Al liberarlo, la clave desaparece.</summary>
        public static X509Certificate2 Create()
        {
            using RSA key = RSA.Create(3072);
            var request = new CertificateRequest(Subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid(CodeSigning) }, true));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
            DateTimeOffset now = DateTimeOffset.UtcNow;
            return request.CreateSelfSigned(now.AddDays(-1), now.AddYears(Years));
        }

        /// <summary>
        /// Comprueba que es un certificado de ShellEd y que solo sirve para firmar programas: no puede avalar otros
        /// certificados ni identificar sitios web.
        /// </summary>
        public static bool IsOwn(X509Certificate2 certificate)
        {
            var usages = certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().ToList();
            var constraints = certificate.Extensions.OfType<X509BasicConstraintsExtension>().ToList();
            var keyUsages = certificate.Extensions.OfType<X509KeyUsageExtension>().ToList();
            return certificate.Subject == Subject && certificate.Issuer == Subject
                && usages.Count == 1 && usages[0].EnhancedKeyUsages.Count == 1 && usages[0].EnhancedKeyUsages[0].Value == CodeSigning
                && constraints.Count == 1 && !constraints[0].CertificateAuthority
                && keyUsages.Count == 1 && keyUsages[0].KeyUsages == X509KeyUsageFlags.DigitalSignature;
        }

        public static bool IsValidNow(X509Certificate2 certificate)
        {
            return certificate.NotBefore <= DateTime.Now && certificate.NotAfter > DateTime.Now;
        }
    }
}
