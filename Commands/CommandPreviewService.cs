using System;
using System.Collections.Generic;
using System.Linq;

namespace ShellEd
{
    /// <summary>Construye la línea de registro y sus muestras de sustitución, sin ejecutar el comando.</summary>
    internal static class CommandPreviewService
    {
        public static string BuildCommandLine(MenuEntry entry)
        {
            if (HasOriginalCommand(entry))
            {
                return entry.RegistryMetadata.Locations.First().OriginalCommandLine;
            }

            return BuildEnteredCommandLine(entry);
        }

        public static string BuildEnteredCommandLine(MenuEntry entry)
        {
            string executable = entry.Executable ?? String.Empty;
            string parameters = entry.Parameters ?? String.Empty;
            if (parameters.Length == 0)
            {
                return executable;
            }

            if (executable.Length == 0)
            {
                return parameters;
            }

            return executable + " " + parameters;
        }

        public static IList<CommandPreviewExample> BuildExamples(MenuEntry entry)
        {
            List<CommandPreviewExample> examples = new List<CommandPreviewExample>();
            string executable = entry.Executable ?? String.Empty;
            if (executable.Length == 0)
            {
                examples.Add(new CommandPreviewExample("Escribe la ruta del ejecutable para ver las muestras."));
                return examples;
            }

            string commandLine = BuildCommandLine(entry);
            string parameters = entry.Parameters ?? String.Empty;
            string registryLineTitle = entry is OwnModernMenuEntry
                ? "Comando que se guardará"
                : HasOriginalCommand(entry)
                ? "Línea original que se conservará en el Registro"
                : "Línea que se guardará en el Registro";
            CommandPreviewExample registryLine = new CommandPreviewExample(registryLineTitle);
            registryLine.Lines.Add(new CommandPreviewLine(commandLine));
            examples.Add(registryLine);
            if (!HasFileWildcard(parameters))
            {
                return examples;
            }

            examples.Add(CreateExample("Un archivo, sin espacios",
                commandLine, @"C:\ShellEd\archivo.txt"));
            examples.Add(CreateExample("Un archivo, con espacios",
                commandLine, @"C:\Documentos de ejemplo\archivo final.txt"));

            CommandPreviewExample multipleFiles = new CommandPreviewExample(
                "Varios archivos (sustituciones de ejemplo por separado)");
            multipleFiles.Lines.Add(CreateLine(commandLine, @"C:\ShellEd\uno.txt"));
            multipleFiles.Lines.Add(CreateLine(commandLine, @"C:\Documentos\archivo's dos.txt"));
            examples.Add(multipleFiles);
            return examples;
        }

        private static bool HasFileWildcard(string parameters)
        {
            return parameters.IndexOf("%v", StringComparison.OrdinalIgnoreCase) >= 0
                || parameters.IndexOf("%1", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool HasOriginalCommand(MenuEntry entry)
        {
            MenuEntryRegistryLocation original = entry?.RegistryMetadata?.Locations.FirstOrDefault();
            return original?.OriginalCommandLine != null
                && String.Equals(entry.Executable, original.OriginalExecutable, StringComparison.Ordinal)
                && String.Equals(entry.Parameters, original.OriginalParameters, StringComparison.Ordinal);
        }

        private static CommandPreviewExample CreateExample(string title, string commandLine, string samplePath)
        {
            CommandPreviewExample example = new CommandPreviewExample(title);
            example.Lines.Add(CreateLine(commandLine, samplePath));
            return example;
        }

        private static CommandPreviewLine CreateLine(string commandLine, string samplePath)
        {
            string replaced = commandLine
                .Replace("%v", samplePath, StringComparison.OrdinalIgnoreCase)
                .Replace("%1", samplePath, StringComparison.OrdinalIgnoreCase);
            return new CommandPreviewLine(replaced);
        }
    }
}
