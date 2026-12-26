using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace ShellEd.ExplorerExtension
{
    /// <summary>Entrada que falla al leer su contenido, dentro de la misma protección que las reales.</summary>
    [ComVisible(true), ClassInterface(ClassInterfaceType.None), Guid(ClassId)]
    public sealed class FaultyCommand : MenuCommand
    {
        public const string ClassId = "5c1de7b2-9a64-4f0e-8d37-0000000fa170";
        private static readonly string Folder = Path.GetFullPath(
            Path.Combine(Path.GetDirectoryName(typeof(FaultyCommand).Assembly.Location), "..", "data"));

        static FaultyCommand() => ProcessLifetime.IdleLimit = TimeSpan.FromSeconds(4);

        internal override bool IsRoot => true;

        internal override ModernMenuNode ReadNode()
        {
            Fail(File.ReadAllText(Path.Combine(Folder, "fallo.txt")));
            return new ModernMenuNode { Title = "Sana" };
        }

        internal static void Fail(string fault)
        {
            switch (fault)
            {
                case "excepcion":
                    throw new InvalidOperationException("Fallo provocado.");
                case "excepcion en otro hilo":
                    new Thread(() => throw new InvalidOperationException("Fallo provocado.")).Start();
                    Thread.Sleep(30000);
                    break;
                case "memoria no valida":
                    Marshal.Copy(new byte[] { 1 }, 0, new IntPtr(0x7ff000000000), 1);
                    break;
                case "desbordamiento de pila":
                    Overflow(0);
                    break;
                case "cierre brusco":
                    Process.GetCurrentProcess().Kill();
                    break;
                case "bloqueo de 30 s":
                    Thread.Sleep(30000);
                    break;
                case "bucle sin fin":
                    while (true) { }
                case "tarea en segundo plano":
                    ProcessLifetime.Hold();
                    new Thread(() =>
                    {
                        Thread.Sleep(13000);
                        File.WriteAllText(Path.Combine(Folder, "terminada.txt"), string.Empty);
                        ProcessLifetime.Release();
                    }).Start();
                    break;
            }
        }

        private static int Overflow(int depth) => depth < 0 ? 0 : Overflow(depth + 1) + depth;
    }

    /// <summary>Se bloquea al crearse, antes de que la protección empiece a contar.</summary>
    [ComVisible(true), ClassInterface(ClassInterfaceType.None), Guid(ClassId)]
    public sealed class StuckCommand : MenuCommand
    {
        public const string ClassId = "5c1de7b2-9a64-4f0e-8d37-0000000fa171";

        public StuckCommand() => Thread.Sleep(30000);

        internal override ModernMenuNode ReadNode() => new() { Title = "Tarde" };
    }
}
