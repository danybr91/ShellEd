using System;
using System.Collections.Generic;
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
    internal static class ShellContextMenuReader
    {
        private const uint MenuItemType = 0x00000100;
        private const uint MenuItemState = 0x00000001;
        private const uint MenuItemSubmenu = 0x00000004;
        private const uint MenuItemBitmap = 0x00000080;
        private const uint MenuItemString = 0x00000040;
        private const uint MenuSeparator = 0x00000800;
        private const uint MenuDisabled = 0x00000003;
        private const uint ContextMenuNormal = 0x00000000;
        private const uint ContextMenuExtendedVerbs = 0x00000100;

        private static readonly Guid ShellFolderId = new Guid("000214E6-0000-0000-C000-000000000046");
        private static readonly Guid ShellViewId = new Guid("000214E3-0000-0000-C000-000000000046");
        private static readonly Guid ContextMenuId = new Guid("000214E4-0000-0000-C000-000000000046");

        [DllImport("shell32.dll")]
        private static extern int SHGetDesktopFolder(out IShellFolderNative folder);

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

        public static Task<IList<MenuEntry>> ReadFolderBackgroundAsync(string folderPath, IntPtr owner, bool includeExtended)
        {
            TaskCompletionSource<IList<MenuEntry>> completion =
                new TaskCompletionSource<IList<MenuEntry>>(TaskCreationOptions.RunContinuationsAsynchronously);

            Thread thread = new Thread(() =>
            {
                try
                {
                    completion.SetResult(ReadFolderBackground(folderPath, owner, includeExtended));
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

        private static IList<MenuEntry> ReadFolderBackground(string folderPath, IntPtr owner, bool includeExtended)
        {
            bool initializedCom = CoInitializeEx(IntPtr.Zero, 0x2) >= 0;
            IntPtr folderPidl = IntPtr.Zero;
            IntPtr menu = IntPtr.Zero;
            IShellFolderNative desktop = null;
            IShellFolderNative folder = null;
            IShellViewNative view = null;
            IContextMenuNative contextMenu = null;

            try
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

                Guid contextMenuId = ContextMenuId;
                Marshal.ThrowExceptionForHR(view.GetItemObject(0, ref contextMenuId, out contextMenu));

                menu = CreatePopupMenu();
                if (menu == IntPtr.Zero)
                {
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                }

                uint flags = includeExtended ? ContextMenuExtendedVerbs : ContextMenuNormal;
                Marshal.ThrowExceptionForHR(contextMenu.QueryContextMenu(menu, 0, 1, 0x7FFF, flags));
                return ReadItems(menu);
            }
            finally
            {
                if (menu != IntPtr.Zero)
                {
                    DestroyMenu(menu);
                }
                if (folderPidl != IntPtr.Zero)
                {
                    CoTaskMemFree(folderPidl);
                }
                if (contextMenu != null && Marshal.IsComObject(contextMenu))
                {
                    Marshal.ReleaseComObject(contextMenu);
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

        private static IList<MenuEntry> ReadItems(IntPtr menu)
        {
            List<MenuEntry> entries = new List<MenuEntry>();
            int count = GetMenuItemCount(menu);
            for (uint index = 0; index < count; index++)
            {
                MenuItemInfo info = new MenuItemInfo
                {
                    Size = (uint)Marshal.SizeOf<MenuItemInfo>(),
                    Mask = MenuItemType | MenuItemState | MenuItemSubmenu | MenuItemBitmap | MenuItemString,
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
                        entries.Add(new MenuEntry { IsSeparator = true, IsReadOnly = true });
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

                    MenuEntry entry = new MenuEntry
                    {
                        Name = name,
                        Kind = info.Submenu == IntPtr.Zero ? MenuEntryKind.Command : MenuEntryKind.Menu,
                        IsEnabled = (info.State & MenuDisabled) == 0,
                        IsReadOnly = true,
                        ShortcutText = shortcut,
                        DisplayIcon = ReadBitmap(info.Bitmap)
                    };

                    if (info.Submenu != IntPtr.Zero)
                    {
                        foreach (MenuEntry child in ReadItems(info.Submenu))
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

            return entries;
        }

        private static ImageSource ReadBitmap(IntPtr bitmap)
        {
            if (bitmap == IntPtr.Zero || bitmap.ToInt64() <= 0xFFFF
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
