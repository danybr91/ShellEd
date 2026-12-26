using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace ShellEd
{
    /// <summary>Procesos en los que Windows ha cargado el componente del menú moderno.</summary>
    internal static class ModernComponentHosts
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetPackageFullName(IntPtr process, ref int length, StringBuilder name);

        /// <summary>Cierra los de unos huecos, o todos. Nunca toca un proceso que no tenga cargado el componente.</summary>
        public static void Close(string componentFolder, IReadOnlyCollection<int> slots = null)
        {
            foreach (Process process in Process.GetProcessesByName("dllhost"))
            {
                using (process)
                {
                    try
                    {
                        if (!HasComponent(process, componentFolder) || (slots != null && !Belongs(process, slots))) continue;
                        process.Kill();
                        process.WaitForExit(5000);
                    }
                    catch (Exception error) when (error is Win32Exception or InvalidOperationException)
                    {
                        // Es de otro usuario o ya se ha cerrado.
                    }
                }
            }
        }

        private static bool HasComponent(Process process, string componentFolder)
        {
            return process.Modules.Cast<ProcessModule>()
                .Any(module => module.FileName.StartsWith(componentFolder + "\\", StringComparison.OrdinalIgnoreCase));
        }

        private static bool Belongs(Process process, IReadOnlyCollection<int> slots)
        {
            int length = 256;
            var name = new StringBuilder(length);
            // Si Windows no dice de qué paquete es, se cierra igualmente: lo volverá a abrir cuando lo necesite.
            return GetPackageFullName(process.Handle, ref length, name) != 0
                || slots.Any(slot => name.ToString().StartsWith(ModernPackageBuilder.GetPackageName(slot) + "_", StringComparison.OrdinalIgnoreCase));
        }
    }
}
