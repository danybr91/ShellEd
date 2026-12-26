using System;
using System.Runtime.InteropServices;

namespace ShellEd
{
    internal static class ExplorerMenus
    {
        private const int AssociationsChanged = 0x08000000;

        /// <summary>
        /// Avisa al Explorador de que han cambiado las entradas de los menús. Sin el aviso puede seguir usando, en cada tipo
        /// de archivo, las que había la última vez que abrió su menú.
        /// </summary>
        public static void NotifyChanged() => SHChangeNotify(AssociationsChanged, 0, IntPtr.Zero, IntPtr.Zero);

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
    }
}
