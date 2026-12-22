using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace ShellEd.Probe
{
    /// <summary>Comprueba ShellEd con un Registro y unas carpetas de prueba, sin tocar el menú real.</summary>
    internal static class Program
    {
        private static readonly Dictionary<string, Action> Groups = new(StringComparer.OrdinalIgnoreCase)
        {
            ["submenus"] = SubmenuChecks.Run
        };

        private static int failures;

        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            foreach (string name in args.Length > 0 ? args : Groups.Keys.ToArray())
            {
                Console.WriteLine($"== {name}");
                try
                {
                    Groups[name]();
                }
                catch (Exception error)
                {
                    Check("Sin errores inesperados: " + error, false);
                }
            }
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