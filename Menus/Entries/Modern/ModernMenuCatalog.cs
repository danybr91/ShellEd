using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
            public string PackageFamilyName { get; set; }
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
                $packages = @(Get-AppxPackage | Where-Object { $_.InstallLocation } | Select-Object Name, PackageFamilyName, InstallLocation)
                ConvertTo-Json -InputObject $packages -Compress
                """;
            string json = await WindowsPowerShell.RunAsync(script, cancellation).ConfigureAwait(false);

            var packages = JsonSerializer.Deserialize<List<Package>>(json) ?? new List<Package>();
            var entries = new List<ModernMenuEntry>();
            int unreadable = 0;
            // Las entradas propias se leen de sus archivos.
            foreach (var package in packages.Where(package => !ModernPackageBuilder.IsOwnPackage(package.Name)))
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
                                entries.Add(new ModernMenuEntry(package.Name, id, type, clsid.ToString("B"), package.PackageFamilyName));
                            }
                        }
                    }
                }
                catch (Exception errorReading) when (errorReading is IOException or UnauthorizedAccessException or XmlException)
                {
                    unreadable++;
                }
            }
            ModernMenuEntry.AssignExtensions(entries);
            return (entries.OrderBy(entry => entry.Package).ThenBy(entry => entry.Name).ToList(), unreadable);
        }
    }
}
