using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ShellEd
{
    /// <summary>Lee y compone las entradas del menú contextual que proporciona Windows Shell.</summary>
    public sealed partial class WindowsMenuEntry
    {
        private const uint MenuItemType = 0x00000100;
        private const uint MenuItemId = 0x00000002;
        private const uint MenuDefault = 0x00001000;
        private const uint MenuItemState = 0x00000001;
        private const uint MenuItemSubmenu = 0x00000004;
        private const uint MenuItemBitmap = 0x00000080;
        private const uint MenuItemString = 0x00000040;
        private const uint MenuSeparator = 0x00000800;
        private const uint MenuDisabled = 0x00000003;
        private const uint WmInitMenuPopup = 0x0117;
        private const uint ContextMenuNormal = 0x00000000;
        private const uint ContextMenuCanRename = 0x00000010;
        private const uint ContextMenuItem = 0x00000080;
        private const uint ContextMenuExtendedVerbs = 0x00000100;

        private static readonly object readLock = new object();
        private static readonly Guid ShellFolderId = new Guid("000214E6-0000-0000-C000-000000000046");
        private static readonly Guid ShellViewId = new Guid("000214E3-0000-0000-C000-000000000046");
        private static readonly Guid ContextMenuId = new Guid("000214E4-0000-0000-C000-000000000046");

        [DllImport("shell32.dll")]
        private static extern int SHGetDesktopFolder(out IShellFolderNative folder);

        [DllImport("shell32.dll")]
        private static extern int SHBindToParent(IntPtr itemPidl, ref Guid interfaceId,
            [MarshalAs(UnmanagedType.Interface)] out IShellFolderNative parent, out IntPtr childPidl);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr CreatePopupMenu();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyMenu(IntPtr menu);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetMenuItemInfo(IntPtr menu, uint item, bool byPosition, ref MenuItemInfo info);

        [DllImport("user32.dll")]
        private static extern int GetMenuItemCount(IntPtr menu);

        [DllImport("gdi32.dll", EntryPoint = "GetObjectW", SetLastError = true)]
        private static extern int GetObject(IntPtr handle, int size, out BitmapInfo bitmapInfo);

        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(IntPtr reserved, uint coInit);

        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        [DllImport("ole32.dll")]
        private static extern void CoTaskMemFree(IntPtr memory);

        /// <summary>Evita consultas simultáneas: extensiones como la de Notepad++ comparten su estado y, si se cruzan dos, repiten su entrada.</summary>
        private static IList<MenuEntry> ReadExclusively(Func<IList<MenuEntry>> read)
        {
            bool entered = false;
            try
            {
                // Una extensión bloqueada no debe impedir para siempre las consultas siguientes.
                Monitor.TryEnter(readLock, TimeSpan.FromSeconds(10), ref entered);
                return read();
            }
            finally
            {
                if (entered) Monitor.Exit(readLock);
            }
        }

        public static Task<IList<MenuEntry>> ReadFolderBackgroundAsync(string folderPath, IntPtr owner, bool includeExtended, bool isDesktop)
        {
            TaskCompletionSource<IList<MenuEntry>> completion =
                new TaskCompletionSource<IList<MenuEntry>>(TaskCreationOptions.RunContinuationsAsynchronously);

            Thread thread = new Thread(() =>
            {
                try
                {
                    completion.SetResult(ReadExclusively(() => ReadFolderBackground(folderPath, owner, includeExtended, isDesktop)));
                }
                catch (Exception error)
                {
                    completion.SetException(error);
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            return completion.Task;
        }

        public static Task<IList<MenuEntry>> ReadFolderAsync(string folderPath, IntPtr owner, bool includeExtended)
        {
            return ReadItemAsync(folderPath, owner, includeExtended);
        }

        public static Task<IList<MenuEntry>> ReadFileAsync(string filePath, IntPtr owner, bool includeExtended)
        {
            return ReadItemAsync(filePath, owner, includeExtended);
        }

        public static Task<IList<MenuEntry>> ReadFileByExtensionAsync(string extension,
            string sampleFilePath, IntPtr owner, bool includeExtended)
        {
            TaskCompletionSource<IList<MenuEntry>> completion =
                new TaskCompletionSource<IList<MenuEntry>>(TaskCreationOptions.RunContinuationsAsynchronously);

            Thread thread = new Thread(() =>
            {
                try
                {
                    completion.SetResult(ReadExclusively(() => ReadFileByExtension(extension, sampleFilePath, owner, includeExtended)));
                }
                catch (Exception error)
                {
                    completion.SetException(error);
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            return completion.Task;
        }

        private static IList<MenuEntry> ReadFileByExtension(string extension,
            string sampleFilePath, IntPtr owner, bool includeExtended)
        {
            if (!IsSafeExtension(extension))
            {
                throw new ArgumentException("La extensión no es válida.", nameof(extension));
            }

            if (!String.IsNullOrWhiteSpace(sampleFilePath) && File.Exists(sampleFilePath)
                && String.Equals(Path.GetExtension(sampleFilePath), extension, StringComparison.OrdinalIgnoreCase))
            {
                return ReadItem(sampleFilePath, owner, includeExtended);
            }

            string temporaryDirectory = Path.Combine(Path.GetTempPath(), "ShellEd-" + Guid.NewGuid().ToString("N"));
            string temporaryFile = Path.Combine(temporaryDirectory, "preview" + extension);
            try
            {
                Directory.CreateDirectory(temporaryDirectory);
                using (new FileStream(temporaryFile, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                {
                }

                return ReadItem(temporaryFile, owner, includeExtended);
            }
            finally
            {
                try
                {
                    if (File.Exists(temporaryFile))
                    {
                        File.Delete(temporaryFile);
                    }
                    if (Directory.Exists(temporaryDirectory))
                    {
                        Directory.Delete(temporaryDirectory);
                    }
                }
                catch
                {
                }
            }
        }

        private static bool IsSafeExtension(string extension)
        {
            return !String.IsNullOrWhiteSpace(extension) && extension[0] == '.'
                && extension.Length <= 33 && extension.Length > 1
                && !extension.Contains("..") && !extension.EndsWith(".", StringComparison.Ordinal)
                && extension.Substring(1).All(character => Char.IsLetterOrDigit(character)
                    || character == '.' || character == '_' || character == '-');
        }

        private static Task<IList<MenuEntry>> ReadItemAsync(string itemPath, IntPtr owner, bool includeExtended)
        {
            TaskCompletionSource<IList<MenuEntry>> completion =
                new TaskCompletionSource<IList<MenuEntry>>(TaskCreationOptions.RunContinuationsAsynchronously);

            Thread thread = new Thread(() =>
            {
                try
                {
                    completion.SetResult(ReadExclusively(() => ReadItem(itemPath, owner, includeExtended)));
                }
                catch (Exception error)
                {
                    completion.SetException(error);
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            return completion.Task;
        }

        private static IList<MenuEntry> ReadItem(string itemPath, IntPtr owner, bool includeExtended)
        {
            bool initializedCom = CoInitializeEx(IntPtr.Zero, 0x2) >= 0;
            IntPtr itemPidl = IntPtr.Zero;
            IntPtr menu = IntPtr.Zero;
            IShellFolderNative desktop = null;
            IShellFolderNative parent = null;
            IContextMenuNative contextMenu = null;

            try
            {
                Marshal.ThrowExceptionForHR(SHGetDesktopFolder(out desktop));
                uint attributes = 0;
                uint eaten;
                Marshal.ThrowExceptionForHR(desktop.ParseDisplayName(owner, IntPtr.Zero, itemPath,
                    out eaten, out itemPidl, ref attributes));

                Guid shellFolderId = ShellFolderId;
                IntPtr childPidl;
                Marshal.ThrowExceptionForHR(SHBindToParent(itemPidl, ref shellFolderId,
                    out parent, out childPidl));

                Guid contextMenuId = ContextMenuId;
                IntPtr[] childPidls = { childPidl };
                Marshal.ThrowExceptionForHR(parent.GetUIObjectOf(owner, 1, childPidls,
                    ref contextMenuId, IntPtr.Zero, out contextMenu));

                menu = CreatePopupMenu();
                if (menu == IntPtr.Zero)
                {
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                }

                uint flags = includeExtended ? ContextMenuExtendedVerbs : ContextMenuNormal;
                flags |= ContextMenuItem | ContextMenuCanRename;
                Marshal.ThrowExceptionForHR(contextMenu.QueryContextMenu(menu, 0, 1, 0x7FFF, flags));
                return ReadItems(menu, contextMenu, true);
            }
            finally
            {
                if (menu != IntPtr.Zero)
                {
                    DestroyMenu(menu);
                }
                if (contextMenu != null && Marshal.IsComObject(contextMenu))
                {
                    Marshal.ReleaseComObject(contextMenu);
                }
                if (parent != null && Marshal.IsComObject(parent))
                {
                    Marshal.ReleaseComObject(parent);
                }
                if (desktop != null && Marshal.IsComObject(desktop))
                {
                    Marshal.ReleaseComObject(desktop);
                }
                if (itemPidl != IntPtr.Zero)
                {
                    CoTaskMemFree(itemPidl);
                }
                if (initializedCom)
                {
                    CoUninitialize();
                }
            }
        }

        [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
        private interface IShellWindowsNative
        {
            [DispId(0x60020008)]
            [return: MarshalAs(UnmanagedType.IDispatch)]
            object FindWindowSW(ref object location, ref object root, int windowClass, out int hwnd, int options);
        }

        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IServiceProviderNative
        {
            void QueryService(ref Guid service, ref Guid iid, out IShellBrowserNative browser);
        }

        [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellBrowserNative
        {
            void _VtblGap1_12();
            void QueryActiveShellView(out IShellViewNative view);
        }

        private static IShellViewNative GetDesktopView()
        {
            const int SwcDesktop = 8;
            const int SwfoNeedDispatch = 1;
            Guid shellWindowsId = new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
            Guid topLevelBrowser = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
            Guid browserId = typeof(IShellBrowserNative).GUID;
            IShellWindowsNative windows = null;
            IServiceProviderNative provider = null;
            IShellBrowserNative browser = null;
            try
            {
                windows = (IShellWindowsNative)Activator.CreateInstance(Type.GetTypeFromCLSID(shellWindowsId));
                object location = 0;
                object root = null;
                provider = (IServiceProviderNative)windows.FindWindowSW(ref location, ref root,
                    SwcDesktop, out _, SwfoNeedDispatch);
                if (provider == null)
                {
                    throw new InvalidOperationException("No se encontró la vista del Escritorio.");
                }
                provider.QueryService(ref topLevelBrowser, ref browserId, out browser);
                browser.QueryActiveShellView(out IShellViewNative view);
                return view;
            }
            finally
            {
                if (browser != null)
                {
                    Marshal.ReleaseComObject(browser);
                }
                if (provider != null)
                {
                    Marshal.ReleaseComObject(provider);
                }
                if (windows != null)
                {
                    Marshal.ReleaseComObject(windows);
                }
            }
        }


        private static IList<MenuEntry> ReadFolderBackground(string folderPath, IntPtr owner, bool includeExtended, bool isDesktop)
        {
            bool initializedCom = CoInitializeEx(IntPtr.Zero, 0x2) >= 0;
            IntPtr folderPidl = IntPtr.Zero;
            IShellFolderNative desktop = null;
            IShellFolderNative folder = null;
            IShellViewNative view = null;

            try
            {
                if (isDesktop)
                {
                    view = GetDesktopView();
                    IList<MenuEntry> entries = ReadViewMenu(view, includeExtended);
                    // Al leer el menú desde otro proceso, Explorer no comparte los verbos y los iconos pueden perder el canal alfa.
                    try
                    {
                        Marshal.ThrowExceptionForHR(SHGetDesktopFolder(out desktop));
                        CompleteDesktopEntries(desktop, owner, entries, includeExtended);
                    }
                    catch (COMException)
                    {
                        // Si falla la vista auxiliar, conservar el menú de Explorer.
                    }
                    return entries;
                }
                else
                {
                    Marshal.ThrowExceptionForHR(SHGetDesktopFolder(out desktop));
                    uint attributes = 0;
                    uint eaten;
                    Marshal.ThrowExceptionForHR(desktop.ParseDisplayName(owner, IntPtr.Zero, folderPath,
                        out eaten, out folderPidl, ref attributes));

                    Guid shellFolderId = ShellFolderId;
                    Marshal.ThrowExceptionForHR(desktop.BindToObject(folderPidl, IntPtr.Zero,
                        ref shellFolderId, out folder));

                    Guid shellViewId = ShellViewId;
                    Marshal.ThrowExceptionForHR(folder.CreateViewObject(owner, ref shellViewId, out view));
                }

                return ReadViewMenu(view, includeExtended);
            }
            finally
            {
                if (folderPidl != IntPtr.Zero)
                {
                    CoTaskMemFree(folderPidl);
                }
                if (view != null && Marshal.IsComObject(view))
                {
                    Marshal.ReleaseComObject(view);
                }
                if (folder != null && Marshal.IsComObject(folder))
                {
                    Marshal.ReleaseComObject(folder);
                }
                if (desktop != null && Marshal.IsComObject(desktop))
                {
                    Marshal.ReleaseComObject(desktop);
                }
                if (initializedCom)
                {
                    CoUninitialize();
                }
            }
        }

        private static void CompleteDesktopEntries(IShellFolderNative desktop, IntPtr owner,
            IList<MenuEntry> entries, bool includeExtended)
        {
            var pending = entries.Where(entry => !entry.IsSeparator).ToList();
            // Algunas extensiones aún no están disponibles en la primera consulta local.
            for (int attempt = 0; attempt < 2 && pending.Count > 0; attempt++)
            {
                Guid viewId = ShellViewId;
                Marshal.ThrowExceptionForHR(desktop.CreateViewObject(owner, ref viewId, out var localView));
                try
                {
                    foreach (var item in ReadViewMenu(localView, includeExtended))
                    {
                        var entry = pending.FirstOrDefault(e => e.Name == item.Name && e.Kind == item.Kind);
                        if (entry != null)
                        {
                            entry.Verb = item.Verb ?? entry.Verb;
                            if (entry.DisplayIcon != null)
                            {
                                if (item.DisplayIcon == null) continue;
                                entry.DisplayIcon = item.DisplayIcon;
                            }
                            pending.Remove(entry);
                        }
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(localView);
                }
            }
        }

        private static IList<MenuEntry> ReadViewMenu(IShellViewNative view, bool includeExtended)
        {
            IntPtr menu = IntPtr.Zero;
            IContextMenuNative contextMenu = null;
            try
            {
                Guid contextMenuId = ContextMenuId;
                Marshal.ThrowExceptionForHR(view.GetItemObject(0, ref contextMenuId, out contextMenu));

                menu = CreatePopupMenu();
                if (menu == IntPtr.Zero)
                {
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                }

                uint flags = includeExtended ? ContextMenuExtendedVerbs : ContextMenuNormal;
                Marshal.ThrowExceptionForHR(contextMenu.QueryContextMenu(menu, 0, 1, 0x7FFF, flags));
                return ReadItems(menu, contextMenu, true);
            }
            finally
            {
                if (menu != IntPtr.Zero)
                {
                    DestroyMenu(menu);
                }
                if (contextMenu != null && Marshal.IsComObject(contextMenu))
                {
                    Marshal.ReleaseComObject(contextMenu);
                }
            }
        }

        private static string? GetVerb(IContextMenuNative contextMenu, uint id)
        {
            const uint GcsVerbW = 4;
            if (id == 0 || id > 0x7FFF)
            {
                return null;
            }

            var buffer = new StringBuilder(256);
            return contextMenu.GetCommandString(id - 1, GcsVerbW, IntPtr.Zero, buffer, (uint)buffer.Capacity) == 0
                ? buffer.ToString() : null;
        }

        private static IList<MenuEntry> ReadItems(IntPtr menu, IContextMenuNative contextMenu, bool readVerbs = false)
        {
            List<MenuEntry> entries = new List<MenuEntry>();
            int count = GetMenuItemCount(menu);
            for (uint index = 0; index < count; index++)
            {
                MenuItemInfo info = new MenuItemInfo
                {
                    Size = (uint)Marshal.SizeOf<MenuItemInfo>(),
                    Mask = MenuItemType | MenuItemId | MenuItemState | MenuItemSubmenu | MenuItemBitmap | MenuItemString,
                    Text = Marshal.AllocHGlobal(2048),
                    TextLength = 1023
                };

                try
                {
                    Marshal.WriteInt16(info.Text, 0);
                    if (!GetMenuItemInfo(menu, index, true, ref info))
                    {
                        continue;
                    }

                    if ((info.Type & MenuSeparator) != 0)
                    {
                        entries.Add(new WindowsMenuEntry { IsSeparator = true });
                        continue;
                    }

                    string name = Marshal.PtrToStringUni(info.Text) ?? String.Empty;
                    string shortcut = null;
                    int shortcutIndex = name.IndexOf('\t');
                    if (shortcutIndex >= 0)
                    {
                        shortcut = name.Substring(shortcutIndex + 1).Trim();
                        name = name.Substring(0, shortcutIndex);
                    }
                    name = name.Replace("&&", "\0").Replace("&", String.Empty).Replace("\0", "&").Trim();

                    MenuEntry entry = new WindowsMenuEntry
                    {
                        Name = name,
                        Verb = readVerbs ? GetVerb(contextMenu, info.Id) : null,
                        IsDefault = (info.State & MenuDefault) != 0,
                        Kind = info.Submenu == IntPtr.Zero ? MenuEntryKind.Command : MenuEntryKind.Menu,
                        IsEnabled = (info.State & MenuDisabled) == 0,
                        ShortcutText = shortcut,
                        DisplayIcon = ReadBitmap(info.Bitmap)
                    };

                    if (info.Submenu != IntPtr.Zero)
                    {
                        InitializeSubmenu(contextMenu, info.Submenu, index);
                        foreach (MenuEntry child in ReadItems(info.Submenu, contextMenu))
                        {
                            entry.Children.Add(child);
                        }
                    }

                    entries.Add(entry);
                }
                finally
                {
                    Marshal.FreeHGlobal(info.Text);
                }
            }

            return NormalizeSeparators(entries);
        }

        private static void InitializeSubmenu(IContextMenuNative contextMenu, IntPtr submenu, uint index)
        {
            IntPtr parameter = new IntPtr((int)(index & 0xFFFF));
            try
            {
                ((IContextMenu3Native)contextMenu).HandleMenuMsg2(WmInitMenuPopup,
                    submenu, parameter, out _);
            }
            catch (InvalidCastException)
            {
                try
                {
                    ((IContextMenu2Native)contextMenu).HandleMenuMsg(WmInitMenuPopup,
                        submenu, parameter);
                }
                catch (InvalidCastException)
                {
                }
            }
        }

        public static IList<MenuEntry> NormalizeSeparators(IEnumerable<MenuEntry> entries)
        {
            List<MenuEntry> normalized = new List<MenuEntry>();
            foreach (MenuEntry entry in entries)
            {
                if (entry == null)
                {
                    continue;
                }

                if (entry.IsSeparator)
                {
                    if (normalized.Count == 0 || normalized[normalized.Count - 1].IsSeparator)
                    {
                        continue;
                    }
                }

                normalized.Add(entry);
            }

            if (normalized.Count > 0 && normalized[normalized.Count - 1].IsSeparator)
            {
                normalized.RemoveAt(normalized.Count - 1);
            }

            return normalized;
        }

        private static ImageSource ReadBitmap(IntPtr bitmap)
        {
            if (bitmap == new IntPtr(-1) || (nuint)bitmap <= 0xFFFF
                || GetObject(bitmap, Marshal.SizeOf<BitmapInfo>(), out BitmapInfo details) == 0
                || details.Width <= 0 || details.Height <= 0)
            {
                return null;
            }

            try
            {
                BitmapSource image = Imaging.CreateBitmapSourceFromHBitmap(bitmap,
                    IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(16, 16));
                image.Freeze();
                return image;
            }
            catch
            {
                return null;
            }
        }

        [ComImport]
        [Guid("000214E6-0000-0000-C000-000000000046")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellFolderNative
        {
            [PreserveSig]
            int ParseDisplayName(IntPtr hwnd, IntPtr bindContext,
                [MarshalAs(UnmanagedType.LPWStr)] string displayName, out uint eaten,
                out IntPtr pidl, ref uint attributes);

            [PreserveSig]
            int EnumObjects(IntPtr hwnd, uint flags, out IntPtr enumerator);

            [PreserveSig]
            int BindToObject(IntPtr pidl, IntPtr bindContext, ref Guid interfaceId,
                out IShellFolderNative folder);

            [PreserveSig]
            int BindToStorage(IntPtr pidl, IntPtr bindContext, ref Guid interfaceId, out IntPtr storage);

            [PreserveSig]
            int CompareIDs(IntPtr parameter, IntPtr first, IntPtr second);

            [PreserveSig]
            int CreateViewObject(IntPtr hwnd, ref Guid interfaceId,
                [MarshalAs(UnmanagedType.Interface)] out IShellViewNative view);

            [PreserveSig]
            int GetAttributesOf(uint count, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IntPtr[] pidls,
                ref uint attributes);

            [PreserveSig]
            int GetUIObjectOf(IntPtr owner, uint count,
                [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] IntPtr[] pidls,
                ref Guid interfaceId, IntPtr reserved,
                [MarshalAs(UnmanagedType.Interface)] out IContextMenuNative contextMenu);
        }

        [ComImport]
        [Guid("000214E3-0000-0000-C000-000000000046")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellViewNative
        {
            [PreserveSig] int GetWindow(out IntPtr hwnd);
            [PreserveSig] int ContextSensitiveHelp([MarshalAs(UnmanagedType.Bool)] bool enterMode);
            [PreserveSig] int TranslateAccelerator(IntPtr message);
            [PreserveSig] int EnableModeless([MarshalAs(UnmanagedType.Bool)] bool enable);
            [PreserveSig] int UIActivate(uint state);
            [PreserveSig] int Refresh();
            [PreserveSig] int CreateViewWindow(IntPtr previousView, IntPtr folderSettings,
                IntPtr shellBrowser, IntPtr viewRectangle, out IntPtr viewWindow);
            [PreserveSig] int DestroyViewWindow();
            [PreserveSig] int GetCurrentInfo(IntPtr folderSettings);
            [PreserveSig] int AddPropertySheetPages(uint reserved, IntPtr callback, IntPtr parameter);
            [PreserveSig] int SaveViewState();
            [PreserveSig] int SelectItem(IntPtr pidl, uint flags);
            [PreserveSig] int GetItemObject(uint item, ref Guid interfaceId,
                [MarshalAs(UnmanagedType.Interface)] out IContextMenuNative contextMenu);
        }

        [ComImport]
        [Guid("000214E4-0000-0000-C000-000000000046")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IContextMenuNative
        {
            [PreserveSig]
            int QueryContextMenu(IntPtr menu, uint indexMenu, uint firstCommand,
                uint lastCommand, uint flags);
            [PreserveSig]
            int InvokeCommand(IntPtr commandInfo);
            [PreserveSig]
            int GetCommandString(UIntPtr command, uint type, IntPtr reserved,
                [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, uint length);
        }

        [ComImport]
        [Guid("000214F4-0000-0000-C000-000000000046")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IContextMenu2Native
        {
            [PreserveSig]
            int QueryContextMenu(IntPtr menu, uint indexMenu, uint firstCommand,
                uint lastCommand, uint flags);
            [PreserveSig]
            int InvokeCommand(IntPtr commandInfo);
            [PreserveSig]
            int GetCommandString(UIntPtr command, uint type, IntPtr reserved,
                IntPtr name, uint length);
            [PreserveSig]
            int HandleMenuMsg(uint message, IntPtr wParam, IntPtr lParam);
        }

        [ComImport]
        [Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IContextMenu3Native
        {
            [PreserveSig]
            int QueryContextMenu(IntPtr menu, uint indexMenu, uint firstCommand,
                uint lastCommand, uint flags);
            [PreserveSig]
            int InvokeCommand(IntPtr commandInfo);
            [PreserveSig]
            int GetCommandString(UIntPtr command, uint type, IntPtr reserved,
                IntPtr name, uint length);
            [PreserveSig]
            int HandleMenuMsg(uint message, IntPtr wParam, IntPtr lParam);
            [PreserveSig]
            int HandleMenuMsg2(uint message, IntPtr wParam, IntPtr lParam, out IntPtr result);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MenuItemInfo
        {
            public uint Size;
            public uint Mask;
            public uint Type;
            public uint State;
            public uint Id;
            public IntPtr Submenu;
            public IntPtr CheckedBitmap;
            public IntPtr UncheckedBitmap;
            public UIntPtr ItemData;
            public IntPtr Text;
            public uint TextLength;
            public IntPtr Bitmap;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfo
        {
            public int Type;
            public int Width;
            public int Height;
            public int WidthBytes;
            public ushort Planes;
            public ushort BitsPixel;
            public IntPtr Bits;
        }
    }
}
