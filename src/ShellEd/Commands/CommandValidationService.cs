using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ShellEd
{
    /// <summary>Describe posibles problemas de ruta y comillas en un comando de Shell.</summary>
    internal static class CommandValidationService
    {
        public static string GetWarning(MenuEntry entry)
        {
            if (entry == null || entry.Kind != MenuEntryKind.Command)
            {
                return null;
            }

            string executable = (entry.Executable ?? String.Empty).Trim();
            if (executable.Length == 0)
            {
                return "Indica la ruta del ejecutable.";
            }

            MenuEntryRegistryLocation original = entry.RegistryMetadata?.Locations.FirstOrDefault();
            bool originalCommandUnchanged = original?.OriginalCommandLine != null
                && String.Equals(entry.Executable, original.OriginalExecutable, StringComparison.Ordinal)
                && String.Equals(entry.Parameters, original.OriginalParameters, StringComparison.Ordinal);
            string originalCommand = original?.OriginalCommandLine?.TrimStart();
            bool originalExecutableWasQuoted = originalCommandUnchanged
                && originalCommand.StartsWith("\"", StringComparison.Ordinal);
            bool executableIsQuoted = IsQuotedExecutable(executable);
            if (executable.Contains('"') && !executableIsQuoted)
            {
                return "Delimita la ruta con comillas dobles de apertura y cierre.";
            }

            string executablePath = executableIsQuoted
                ? executable.Substring(1, executable.Length - 2)
                : executable;
            string expandedExecutablePath = Environment.ExpandEnvironmentVariables(executablePath);
            if (!executableIsQuoted && !originalExecutableWasQuoted && expandedExecutablePath.Contains(' '))
            {
                return "La ruta del ejecutable contiene espacios. Escríbela entre comillas dobles.";
            }

            bool isModern = entry is OwnModernMenuEntry;
            if (isModern && CommandArguments.IsBatchFile(expandedExecutablePath))
            {
                return CommandArguments.BatchFileMessage;
            }

            if (!ExecutableExists(executablePath, isModern))
            {
                return "No se encuentra el ejecutable. Comprueba la ruta completa y sus espacios.";
            }

            CommandPreviewLine preview = new CommandPreviewLine(CommandPreviewService.BuildCommandLine(entry));
            if (preview.HasUnclosedQuote)
            {
                return "Hay una comilla doble sin pareja en los parámetros.";
            }

            foreach (CommandPreviewSegment segment in preview.Segments)
            {
                if (segment.Kind == CommandPreviewSegmentKind.UnquotedWildcard)
                {
                    return "Pon %v o %1 entre comillas dobles; la ruta seleccionada puede contener espacios.";
                }
            }

            if (!String.IsNullOrEmpty(originalCommand)
                && !originalCommand.StartsWith("\"", StringComparison.Ordinal))
            {
                int firstSpace = originalCommand.IndexOfAny(new[] { ' ', '\t', '\r', '\n' });
                if (firstSpace > 0)
                {
                    string firstToken = originalCommand.Substring(0, firstSpace);
                    if (!String.Equals(firstToken, executablePath, StringComparison.OrdinalIgnoreCase))
                    {
                        return "La línea original del Registro no entrecomilla el ejecutable. Windows puede separar la ruta en el primer espacio.";
                    }
                }
            }

            return null;
        }

        private static bool IsQuotedExecutable(string executable)
        {
            return executable.Length >= 2
                && executable[0] == '"'
                && executable[executable.Length - 1] == '"'
                && executable.Substring(1, executable.Length - 2).IndexOf('"') < 0;
        }

        private static bool ExecutableExists(string executable, bool onlyPrograms)
        {
            string expandedExecutable = Environment.ExpandEnvironmentVariables(executable);
            if (File.Exists(expandedExecutable))
            {
                return true;
            }

            string[] extensions = GetExecutableExtensions(expandedExecutable, onlyPrograms);
            if (LooksLikePath(expandedExecutable))
            {
                return FileExistsWithExtensions(expandedExecutable, extensions);
            }

            string path = Environment.GetEnvironmentVariable("PATH") ?? String.Empty;
            string[] directories = path.Split(Path.PathSeparator);
            foreach (string directory in directories)
            {
                string candidate = Path.Combine(directory, expandedExecutable);
                if (File.Exists(candidate) || FileExistsWithExtensions(candidate, extensions))
                {
                    return true;
                }
            }

            return false;
        }

        private static string[] GetExecutableExtensions(string executable, bool onlyPrograms)
        {
            if (Path.HasExtension(executable))
            {
                return Array.Empty<string>();
            }

            // El menú moderno abre el programa sin el intérprete de comandos, que es quien prueba otras extensiones.
            if (onlyPrograms) return new[] { ".exe" };

            string pathExtensions = Environment.GetEnvironmentVariable("PATHEXT");
            if (String.IsNullOrWhiteSpace(pathExtensions))
            {
                pathExtensions = ".COM;.EXE;.BAT;.CMD";
            }

            return pathExtensions.Split(';', StringSplitOptions.RemoveEmptyEntries);
        }

        private static bool FileExistsWithExtensions(string path, IEnumerable<string> extensions)
        {
            foreach (string extension in extensions)
            {
                if (File.Exists(path + extension))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool LooksLikePath(string executable)
        {
            return Path.IsPathRooted(executable)
                || executable.IndexOf('\\') >= 0
                || executable.IndexOf('/') >= 0;
        }

    }
}
