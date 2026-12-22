using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ShellEd
{
    /// <summary>Ejecuta un script en Windows PowerShell, que incluye las órdenes para consultar y registrar paquetes.</summary>
    internal static class WindowsPowerShell
    {
        private const string Header = """
            $ErrorActionPreference = 'Stop'
            $ProgressPreference = 'SilentlyContinue'
            [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)

            """;

        /// <summary>Los datos se pasan como variables de entorno, para que nunca se interpreten como parte del script.</summary>
        internal static async Task<string> RunAsync(string script, CancellationToken cancellation, IDictionary<string, string> variables = null)
        {
            string executable = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-NonInteractive");
            start.ArgumentList.Add("-EncodedCommand");
            start.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(Header + script)));
            // Si ShellEd se ha abierto desde PowerShell 7, heredaría módulos que esta versión no puede cargar.
            start.Environment.Remove("PSModulePath");
            foreach (var (name, value) in variables ?? new Dictionary<string, string>()) start.Environment[name] = value;

            using var process = Process.Start(start) ?? throw new IOException("No se pudo iniciar Windows PowerShell.");
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> errors = process.StandardError.ReadToEndAsync();
            try
            {
                await process.WaitForExitAsync(cancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
                throw;
            }

            string result = await output.ConfigureAwait(false);
            string error = await errors.ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                throw new IOException("No se pudieron consultar los paquetes. " + error.Trim());
            }
            return result.TrimStart('\uFEFF');
        }
    }
}
