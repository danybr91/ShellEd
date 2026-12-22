using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ShellEd
{
    internal interface IModernPackageRegistrar
    {
        /// <summary>Registra los paquetes indicados. Si uno falla, no sigue con los demás.</summary>
        void Register(IReadOnlyDictionary<int, string> packages);

        /// <summary>Quita los paquetes de los huecos indicados. No falla si alguno no está registrado.</summary>
        void Unregister(IReadOnlyCollection<int> slots);

        /// <summary>Cierra los procesos del componente, para poder sustituir sus archivos.</summary>
        void CloseComponent();
    }

    /// <summary>Registra los paquetes para el usuario actual, sin permiso de administrador.</summary>
    internal sealed class ModernPackageRegistrar : IModernPackageRegistrar
    {
        private const string JobVariable = "SHELLED_JOB";
        private const string UntrustedCertificate = "0x800B0109";
        private readonly ModernMenuStorage storage;

        public ModernPackageRegistrar(ModernMenuStorage storage)
        {
            this.storage = storage;
        }

        private sealed class Result
        {
            public string Error { get; set; }
        }

        public void Register(IReadOnlyDictionary<int, string> packages)
        {
            if (packages.Count == 0) return;
            Run("""
                foreach ($package in $job.Packages) { Add-AppxPackage -Path $package -ExternalLocation $job.Folder }
                """, new { Packages = packages.OrderBy(item => item.Key).Select(item => item.Value).ToArray(), Folder = storage.Root });
        }

        public void Unregister(IReadOnlyCollection<int> slots)
        {
            if (slots.Count == 0) return;
            Task removal = Task.Run(() => Run("""
                foreach ($name in $job.Names) {
                    Get-AppxPackage -Name $name | Where-Object Publisher -eq $job.Publisher | ForEach-Object { Remove-AppxPackage -Package $_.PackageFullName }
                }
                """, new { Names = slots.Select(ModernPackageBuilder.GetPackageName).ToArray(), Publisher = ModernCertificate.Subject }));

            // Con el proceso de la entrada abierto, Windows espera más de un minuto. Puede volver a abrirse si se usa el menú.
            do
            {
                ModernComponentHosts.Close(storage.Component, slots);
            }
            while (Task.WaitAny(new[] { removal }, 300) < 0);
            removal.GetAwaiter().GetResult();
        }

        public void CloseComponent() => ModernComponentHosts.Close(storage.Component);

        private static void Run(string script, object job)
        {
            string json = WindowsPowerShell.RunAsync("""
                $job = $env:SHELLED_JOB | ConvertFrom-Json
                $result = @{ Error = $null }
                try {

                """ + script + """

                } catch {
                    $result.Error = $_.Exception.Message
                }
                ConvertTo-Json -InputObject $result -Compress
                """, CancellationToken.None, new Dictionary<string, string> { [JobVariable] = JsonSerializer.Serialize(job) }).GetAwaiter().GetResult();
            string error = JsonSerializer.Deserialize<Result>(json)?.Error;
            if (error == null) return;
            if (error.Contains(UntrustedCertificate, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Este equipo no confía en el certificado de ShellEd. Vuelve a instalarlo desde «Configuración».");
            }

            // El resto del mensaje de Windows son instrucciones para consultar su registro de eventos.
            throw new IOException(error.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0)
                ?? "Windows no ha podido cambiar los paquetes.");
        }
    }
}
