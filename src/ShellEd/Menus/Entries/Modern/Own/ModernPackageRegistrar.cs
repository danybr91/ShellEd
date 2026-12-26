using Microsoft.Win32;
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

        /// <summary>
        /// Sustituye los paquetes registrados por otros más nuevos del mismo hueco. Si uno falla, sigue con los demás.
        /// Devuelve los errores.
        /// </summary>
        IList<string> Update(IReadOnlyDictionary<int, string> packages);

        /// <summary>Quita los paquetes de los huecos indicados. No falla si alguno no está registrado.</summary>
        void Unregister(IReadOnlyCollection<int> slots);

        /// <summary>Nombre y versión de los paquetes que Windows tiene para este usuario, o null si no se puede saber.</summary>
        IReadOnlyDictionary<string, Version> GetRegistered();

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
            public string[] Failures { get; set; }
        }

        public void Register(IReadOnlyDictionary<int, string> packages)
        {
            if (packages.Count == 0) return;
            Run("""
                foreach ($package in $job.Packages) { Add-AppxPackage -Path $package -ExternalLocation $job.Folder }
                """, new { Packages = packages.OrderBy(item => item.Key).Select(item => item.Value).ToArray(), Folder = storage.Root });
        }

        public IList<string> Update(IReadOnlyDictionary<int, string> packages)
        {
            if (packages.Count == 0) return Array.Empty<string>();
            // Es la misma identidad con una versión mayor: Windows la actualiza sin quitarla antes, y si no puede deja la anterior.
            Result result = RunClosing(packages.Keys.ToList(), """
                foreach ($item in $job.Items) {
                    try { Add-AppxPackage -Path $item.Package -ExternalLocation $job.Folder }
                    catch { $result.Failures += "$($item.Name): $($_.Exception.Message)" }
                }
                """, new
            {
                Items = packages.OrderBy(item => item.Key).Select(item => new { Name = $"Menú {item.Key:D3}", Package = item.Value }).ToArray(),
                Folder = storage.Root
            });
            return result.Failures.Select(GetMessage).ToList();
        }

        public void Unregister(IReadOnlyCollection<int> slots)
        {
            if (slots.Count == 0) return;
            RunClosing(slots, """
                foreach ($name in $job.Names) {
                    Get-AppxPackage -Name $name | Where-Object Publisher -eq $job.Publisher | ForEach-Object { Remove-AppxPackage -Package $_.PackageFullName }
                }
                """, new { Names = slots.Select(ModernPackageBuilder.GetPackageName).ToArray(), Publisher = ModernCertificate.Subject });
        }

        public IReadOnlyDictionary<string, Version> GetRegistered()
        {
            using RegistryKey packages = Registry.CurrentUser.OpenSubKey(PackageChangeWatcher.PackagesPath);
            // La clave se llama como el paquete completo: nombre_versión_arquitectura__editor.
            return packages == null ? null : ReadVersions(packages.GetSubKeyNames());
        }

        /// <summary>La versión es null si no se entiende. Si hay varias del mismo paquete, vale la mayor.</summary>
        internal static IReadOnlyDictionary<string, Version> ReadVersions(IEnumerable<string> fullNames)
        {
            return fullNames.Where(ModernPackageBuilder.IsOwnPackage).Select(name => name.Split('_'))
                .GroupBy(parts => parts[0], parts => Version.TryParse(parts.ElementAtOrDefault(1), out Version version) ? version : null, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Max(), StringComparer.OrdinalIgnoreCase);
        }

        public void CloseComponent() => ModernComponentHosts.Close(storage.Component);

        /// <summary>Ejecuta el cambio mientras mantiene cerrados los procesos de esos huecos.</summary>
        private Result RunClosing(IReadOnlyCollection<int> slots, string script, object job)
        {
            Task<Result> change = Task.Run(() => Run(script, job));

            // Con el proceso de la entrada abierto, Windows espera más de un minuto. Puede volver a abrirse si se usa el menú.
            do
            {
                ModernComponentHosts.Close(storage.Component, slots);
            }
            while (Task.WaitAny(new Task[] { change }, 300) < 0);
            return change.GetAwaiter().GetResult();
        }

        private static Result Run(string script, object job)
        {
            string json = WindowsPowerShell.RunAsync("""
                $job = $env:SHELLED_JOB | ConvertFrom-Json
                $result = @{ Error = $null; Failures = @() }
                try {

                """ + script + """

                } catch {
                    $result.Error = $_.Exception.Message
                }
                ConvertTo-Json -InputObject $result -Compress
                """, CancellationToken.None, new Dictionary<string, string> { [JobVariable] = JsonSerializer.Serialize(job) }).GetAwaiter().GetResult();
            Result result = JsonSerializer.Deserialize<Result>(json) ?? new Result();
            result.Failures ??= Array.Empty<string>();
            if (result.Error == null) return result;
            string error = result.Error;
            if (error.Contains(UntrustedCertificate, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Este equipo no confía en el certificado de ShellEd. Vuelve a instalarlo desde «Configuración».");
            }

            throw new IOException(GetMessage(error));
        }

        /// <summary>La primera línea: el resto del mensaje de Windows son instrucciones para consultar su registro de eventos.</summary>
        private static string GetMessage(string error)
        {
            return error.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0)
                ?? "Windows no ha podido cambiar los paquetes.";
        }
    }
}
