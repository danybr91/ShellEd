using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace ShellEd
{
    internal static class ModernMenuCatalog
    {
        private sealed class Package
        {
            public string Name { get; set; }
            public string InstallLocation { get; set; }
        }

        /// <summary>Indica si dos lecturas contienen las mismas extensiones.</summary>
        internal static bool HasSameEntries(IEnumerable<ModernMenuEntry> first, IEnumerable<ModernMenuEntry> second)
        {
            return first.Select(entry => (entry.Package, entry.ItemType, entry.ClassId)).ToHashSet()
                .SetEquals(second.Select(entry => (entry.Package, entry.ItemType, entry.ClassId)));
        }

        internal static async Task<(IList<ModernMenuEntry> Entries, int Unreadable)> LoadAsync(CancellationToken cancellation)
        {
            const string script = """
                $ErrorActionPreference = 'Stop'
                [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
                $packages = @(Get-AppxPackage | Where-Object { $_.InstallLocation } | Select-Object Name, InstallLocation)
                ConvertTo-Json -InputObject $packages -Compress
                """;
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
            start.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(script)));

            using var process = Process.Start(start) ?? throw new IOException("No se pudo consultar la lista de paquetes.");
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

            string json = await output.ConfigureAwait(false);
            string error = await errors.ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                throw new IOException("No se pudieron consultar los paquetes. " + error.Trim());
            }

            var packages = JsonSerializer.Deserialize<List<Package>>(json.TrimStart('\uFEFF')) ?? new List<Package>();
            var entries = new List<ModernMenuEntry>();
            int unreadable = 0;
            foreach (var package in packages)
            {
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    string manifest = Path.Combine(package.InstallLocation, "AppxManifest.xml");
                    using var reader = XmlReader.Create(manifest, new XmlReaderSettings
                    {
                        DtdProcessing = DtdProcessing.Prohibit,
                        XmlResolver = null
                    });
                    var document = XDocument.Load(reader);
                    foreach (var extension in document.Descendants().Where(node =>
                        node.Name.LocalName == "Extension" && (string)node.Attribute("Category") == "windows.fileExplorerContextMenus"))
                    {
                        foreach (var item in extension.Descendants().Where(node => node.Name.LocalName == "ItemType"))
                        {
                            string type = (string)item.Attribute("Type");
                            if (string.IsNullOrWhiteSpace(type)) continue;
                            foreach (var verb in item.Elements().Where(node => node.Name.LocalName == "Verb"))
                            {
                                string id = (string)verb.Attribute("Id");
                                if (string.IsNullOrWhiteSpace(id) || !Guid.TryParse((string)verb.Attribute("Clsid"), out Guid clsid))
                                    continue;
                                entries.Add(new ModernMenuEntry(package.Name, id, type, clsid.ToString("B")));
                            }
                        }
                    }
                }
                catch (Exception errorReading) when (errorReading is IOException or UnauthorizedAccessException or XmlException)
                {
                    unreadable++;
                }
            }
            return (entries.OrderBy(entry => entry.Package).ThenBy(entry => entry.Name).ToList(), unreadable);
        }
    }
}
