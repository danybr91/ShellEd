using ShellEd.ExplorerExtension;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ShellEd.Probe
{
    /// <summary>Comprueba el componente del menú moderno sin registrar ningún paquete ni usar el Explorador.</summary>
    internal static class Program
    {
        private static int failures;

        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            // El componente abre este mismo programa para comprobar qué argumentos recibe.
            if (args.Length > 1 && args[0] == "--anotar")
            {
                string file = args[1] + "." + Guid.NewGuid().ToString("N");
                File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(args.Skip(2).Append("cwd=" + Environment.CurrentDirectory).Append("informes=" + !ErrorReporting.IsDisabled)));
                File.Move(file + ".tmp", file + ".json");
                return 0;
            }

            if (args.Length == 0 || args[0] == "logica") LogicChecks.Run();
            if (args.Length == 0 || args[0] == "com") ComChecks.Run();
            if (args.Length == 0 || args[0] == "fallos") FaultChecks.Run();
            if (args.Length > 0 && args[0] == "tiempos") TimeChecks.Run();
            if (args.Length > 0 && args[0] == "ajustes") TimeChecks.CompareSettings(args.Skip(1));
            Console.WriteLine(failures == 0 ? "Todo correcto." : $"Fallos: {failures}.");
            return failures == 0 ? 0 : 1;
        }

        internal static void Check(string name, bool passed)
        {
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {name}");
            if (!passed) failures++;
        }
    }
}
