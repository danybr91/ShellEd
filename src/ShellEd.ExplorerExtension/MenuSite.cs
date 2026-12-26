using System;
using System.Runtime.InteropServices;

namespace ShellEd.ExplorerExtension
{
    /// <summary>Datos del menú que se está abriendo, según el objeto con el que Windows llama al componente.</summary>
    internal sealed unsafe class MenuSite
    {
        private const uint FileSystemPath = 0x80058000;
        private static readonly Guid ContextMenu = new("000214e4-0000-0000-c000-000000000046");
        private static readonly Guid OleWindow = new("00000114-0000-0000-c000-000000000046");
        private static readonly Guid ServiceProvider = new("6d5140c1-7436-11ce-8034-00aa006009fa");
        private static readonly Guid TopLevelBrowser = new("4c96be40-915c-11cf-99d3-00aa004ae837");
        private static readonly Guid FolderView = new("cde725b0-ccc9-4519-917e-325d72fab4ce");
        private static readonly Guid PersistFolder2 = new("1ac3d9f0-175c-11d1-95be-00609797ea4f");

        [DllImport("user32.dll")]
        private static extern nint GetAncestor(nint window, uint flags);

        [DllImport("user32.dll")]
        private static extern nint GetShellWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassNameW(nint window, char* name, int length);

        [DllImport("shell32.dll")]
        private static extern int SHGetNameFromIDList(nint list, uint kind, out nint name);

        /// <summary>
        /// El menú clásico y el moderno llaman con objetos distintos: solo el del clásico admite a la vez IContextMenu
        /// e IOleWindow. Está comprobado en Windows 11, pero Microsoft no lo documenta.
        /// </summary>
        public bool IsClassic { get; init; }
        public bool IsDesktop { get; init; }

        /// <summary>Carpeta abierta, o null si Windows no la indica.</summary>
        public string Folder { get; init; }

        public static MenuSite Read(nint site)
        {
            bool classic = Supports(site, ContextMenu) && Supports(site, OleWindow);
            nint provider = 0, browser = 0;
            try
            {
                if (Marshal.QueryInterface(site, ServiceProvider, out provider) != 0) return new MenuSite { IsClassic = classic };

                string folder = ReadFolder(provider);
                browser = QueryService(provider, TopLevelBrowser, OleWindow);
                nint window = 0;
                bool hasWindow = browser != 0
                    && ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(browser, 3))(browser, &window) == 0 && window != 0;
                // Sin ventana, el Escritorio se reconoce por su carpeta.
                bool desktop = hasWindow ? IsDesktopWindow(window) : folder != null && string.Equals(folder,
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), StringComparison.OrdinalIgnoreCase);
                return new MenuSite { IsClassic = classic, IsDesktop = desktop, Folder = folder };
            }
            finally
            {
                if (browser != 0) Marshal.Release(browser);
                if (provider != 0) Marshal.Release(provider);
            }
        }

        private static bool IsDesktopWindow(nint window)
        {
            if (window == GetShellWindow()) return true;
            char* name = stackalloc char[64];
            int length = GetClassNameW(GetAncestor(window, 2), name, 64);
            return new string(name, 0, length) is "Progman" or "WorkerW";
        }

        private static string ReadFolder(nint provider)
        {
            nint view = QueryService(provider, FolderView, FolderView), folder = 0;
            if (view == 0) return null;
            try
            {
                Guid id = PersistFolder2;
                if (((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Method(view, 5))(view, &id, &folder) != 0) return null;
                nint list = 0;
                if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(folder, 5))(folder, &list) != 0) return null;
                try
                {
                    if (SHGetNameFromIDList(list, FileSystemPath, out nint name) != 0) return null;
                    string path = Marshal.PtrToStringUni(name);
                    Marshal.FreeCoTaskMem(name);
                    return path;
                }
                finally
                {
                    Marshal.FreeCoTaskMem(list);
                }
            }
            finally
            {
                if (folder != 0) Marshal.Release(folder);
                Marshal.Release(view);
            }
        }

        private static bool Supports(nint target, Guid id)
        {
            if (Marshal.QueryInterface(target, id, out nint found) != 0) return false;
            Marshal.Release(found);
            return true;
        }

        private static nint QueryService(nint provider, Guid service, Guid id)
        {
            nint found = 0;
            return ((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, nint*, int>)Method(provider, 3))(provider, &service, &id, &found) == 0 ? found : 0;
        }

        private static nint Method(nint target, int slot) => (*(nint**)target)[slot];
    }
}
