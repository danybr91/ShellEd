using System;
using System.IO;
using System.Text;

namespace ShellEd
{
    /// <summary>
    /// Sustituye %1 y %v por la ruta elegida. La ruta llega al programa siempre como un solo argumento, aunque tenga
    /// espacios o se haya escrito sin comillas; el resto de los parámetros no cambia.
    /// </summary>
    internal static class CommandArguments
    {
        public const string BatchFileMessage =
            "El menú moderno no admite archivos .bat ni .cmd: Windows los abre con cmd, que puede tomar como órdenes "
            + "caracteres del nombre de un archivo, como & o %. Usa un programa .exe.";

        /// <summary>Aunque se abran sin pedirlo, Windows usa cmd, que cambia los % del nombre incluso entre comillas y toma & como otra orden.</summary>
        public static bool IsBatchFile(string executable)
        {
            string extension = Path.GetExtension((executable ?? string.Empty).Trim().Trim('"').TrimEnd(' ', '.'));
            return extension.Equals(".bat", StringComparison.OrdinalIgnoreCase) || extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase);
        }

        public static bool UsesPath(string parameters)
        {
            for (int index = 0; index < parameters.Length - 1; index++)
            {
                if (IsPathMark(parameters, index)) return true;
            }
            return false;
        }

        public static string Replace(string parameters, string path)
        {
            var result = new StringBuilder();
            bool quoted = false;
            int slashes = 0;
            for (int index = 0; index < parameters.Length; index++)
            {
                char current = parameters[index];
                if (IsPathMark(parameters, index))
                {
                    index++;
                    bool closes = !quoted || (index + 1 < parameters.Length && parameters[index + 1] == '"');
                    // Una barra justo antes de unas comillas las anularía, así que se duplica.
                    if (!quoted) result.Append('\\', slashes).Append('"');
                    result.Append(path);
                    if (closes) result.Append('\\', path.Length - path.TrimEnd('\\').Length);
                    if (!quoted) result.Append('"');
                    slashes = 0;
                    continue;
                }

                if (current == '"' && slashes % 2 == 0) quoted = !quoted;
                slashes = current == '\\' ? slashes + 1 : 0;
                result.Append(current);
            }
            return result.ToString();
        }

        private static bool IsPathMark(string text, int index)
        {
            return text[index] == '%' && index + 1 < text.Length && text[index + 1] is '1' or 'v' or 'V' or 'l' or 'L';
        }
    }
}
