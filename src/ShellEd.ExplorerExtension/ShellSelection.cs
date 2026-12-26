using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ShellEd.ExplorerExtension
{
    /// <summary>Elementos sobre los que se ha abierto el menú.</summary>
    internal static class ShellSelection
    {
        private const uint FileSystemPath = 0x80058000;
        private const uint AttributeFolder = 0x20000000;
        private const uint AttributeStream = 0x00400000;

        /// <summary>Lee hasta <paramref name="maximum"/> elementos. Los que no son archivos ni carpetas del disco se omiten.</summary>
        public static List<(string Path, bool IsFolder)> Read(IntPtr items, int maximum)
        {
            var selection = new List<(string, bool)>();
            if (items == IntPtr.Zero) return selection;

            var array = (IShellItemArray)Marshal.GetUniqueObjectForIUnknown(items);
            try
            {
                Marshal.ThrowExceptionForHR(array.GetCount(out uint count));
                for (uint index = 0; index < count && selection.Count < maximum; index++)
                {
                    if (array.GetItemAt(index, out IShellItem item) != 0) continue;
                    if (item.GetDisplayName(FileSystemPath, out IntPtr name) != 0) continue;
                    string path = Marshal.PtrToStringUni(name);
                    Marshal.FreeCoTaskMem(name);
                    // Un archivo comprimido también se puede abrir como carpeta, pero sigue siendo un archivo.
                    item.GetAttributes(AttributeFolder | AttributeStream, out uint attributes);
                    selection.Add((path, (attributes & (AttributeFolder | AttributeStream)) == AttributeFolder));
                }
            }
            finally
            {
                Marshal.FinalReleaseComObject(array);
            }
            return selection;
        }

        public static uint Count(IntPtr items)
        {
            if (items == IntPtr.Zero) return 0;
            var array = (IShellItemArray)Marshal.GetUniqueObjectForIUnknown(items);
            try
            {
                return array.GetCount(out uint count) == 0 ? count : 0;
            }
            finally
            {
                Marshal.FinalReleaseComObject(array);
            }
        }
    }
}
