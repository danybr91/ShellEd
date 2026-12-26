using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace ShellEd
{
    /// <summary>
    /// Crea y firma el paquete de un hueco. Solo da al componente una identidad ante Windows: el título, el icono, el
    /// comando y los sitios de la entrada están en su archivo de datos, y cambiarlos no exige otro paquete.
    /// </summary>
    internal static class ModernPackageBuilder
    {
        private const string NamePrefix = "ShellEd.Menu.";
        internal const string LogoName = "logo.png";

        /// <summary>DLL que carga Windows. Si cambia, las reservas firmadas con la anterior dejan de servir.</summary>
        internal const string ComponentPath = @"componente\ShellEd.ExplorerExtension.comhost.dll";
        private const uint StreamCreate = 0x1001;
        private const uint FileAttributeNormal = 0x80;

        public static string GetPackageName(int slot) => NamePrefix + slot.ToString("D3");

        /// <summary>Nombre con el que Windows guarda los ajustes del paquete. El sufijo sale del nombre del certificado.</summary>
        public static string GetFamilyName(int slot) => GetPackageName(slot) + "_t9ga3bpkcrfzr";

        public static bool IsOwnPackage(string name) => name?.StartsWith(NamePrefix, StringComparison.OrdinalIgnoreCase) == true;

        public static void Build(string path, int slot, Version version, X509Certificate2 certificate)
        {
            Pack(path, CreateManifest(slot, version));
            PackageSigner.Sign(path, certificate);
        }

        internal static string CreateManifest(int slot, Version version)
        {
            string classId = ModernMenuSlots.GetClassId(slot).ToString("D");
            string verb = $"Verb Id=\"ShellEd{slot:D3}\" Clsid=\"{classId}\"";
            return $"""
                <?xml version="1.0" encoding="utf-8"?>
                <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10" xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10" xmlns:uap10="http://schemas.microsoft.com/appx/manifest/uap/windows10/10" xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities" xmlns:com="http://schemas.microsoft.com/appx/manifest/com/windows10" xmlns:desktop4="http://schemas.microsoft.com/appx/manifest/desktop/windows10/4" xmlns:desktop5="http://schemas.microsoft.com/appx/manifest/desktop/windows10/5" IgnorableNamespaces="uap uap10 rescap com desktop4 desktop5">
                  <Identity Name="{GetPackageName(slot)}" Publisher="{ModernCertificate.Subject}" Version="{version}" ProcessorArchitecture="x64" />
                  <Properties><DisplayName>ShellEd · Menú {slot:D3}</DisplayName><PublisherDisplayName>ShellEd</PublisherDisplayName><Logo>{LogoName}</Logo><uap10:AllowExternalContent>true</uap10:AllowExternalContent></Properties>
                  <Resources><Resource Language="es-ES" /></Resources>
                  <Dependencies><TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.22000.0" MaxVersionTested="10.0.26200.0" /></Dependencies>
                  <Capabilities><rescap:Capability Name="runFullTrust" /></Capabilities>
                  <Applications><Application Id="App" Executable="componente\ShellEd.exe" uap10:TrustLevel="mediumIL" uap10:RuntimeBehavior="win32App">
                    <uap:VisualElements AppListEntry="none" DisplayName="ShellEd · Menú {slot:D3}" Description="Entrada del menú contextual creada con ShellEd" BackgroundColor="transparent" Square150x150Logo="{LogoName}" Square44x44Logo="{LogoName}" />
                    <Extensions>
                      <com:Extension Category="windows.comServer"><com:ComServer><com:SurrogateServer DisplayName="ShellEd"><com:Class Id="{classId}" Path="{ComponentPath}" ThreadingModel="STA" /></com:SurrogateServer></com:ComServer></com:Extension>
                      <desktop4:Extension Category="windows.fileExplorerContextMenus"><desktop4:FileExplorerContextMenus>
                        <desktop4:ItemType Type="*"><desktop4:{verb} /></desktop4:ItemType>
                        <desktop5:ItemType Type="Directory"><desktop5:{verb} /></desktop5:ItemType>
                        <desktop5:ItemType Type="Directory\Background"><desktop5:{verb} /></desktop5:ItemType>
                      </desktop4:FileExplorerContextMenus></desktop4:Extension>
                    </Extensions></Application></Applications>
                </Package>
                """;
        }

        private static void Pack(string path, string manifest)
        {
            var factory = (IAppxFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("5842a140-ff9f-4166-8f5c-62f5b7b0c781"), true));
            CreateUri("http://www.w3.org/2001/04/xmlenc#sha256", 0x100, IntPtr.Zero, out IntPtr hashMethod);
            SHCreateStreamOnFileEx(path, StreamCreate, FileAttributeNormal, true, IntPtr.Zero, out IStream output);
            try
            {
                var settings = new PackageSettings { HashMethod = hashMethod };
                factory.CreatePackageWriter(output, ref settings, out IAppxPackageWriter writer);
                writer.AddPayloadFile(LogoName, "image/png", 0, CreateStream(ReadLogo()));
                writer.Close(CreateStream(Encoding.UTF8.GetBytes(manifest)));
                output.Commit(0);
            }
            finally
            {
                Marshal.FinalReleaseComObject(output);
                Marshal.Release(hashMethod);
            }
        }

        /// <summary>Un solo icono con fondo transparente para los dos temas: tener uno por tema exige un resources.pri.</summary>
        internal static byte[] ReadLogo()
        {
            using Stream logo = typeof(ModernPackageBuilder).Assembly.GetManifestResourceStream("ShellEd.MenuLogo.png");
            using var copy = new MemoryStream();
            logo.CopyTo(copy);
            return copy.ToArray();
        }

        private static IStream CreateStream(byte[] content)
        {
            return SHCreateMemStream(content, content.Length) ?? throw new OutOfMemoryException();
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHCreateStreamOnFileEx(string file, uint mode, uint attributes, bool create, IntPtr template, out IStream stream);

        [DllImport("shlwapi.dll")]
        private static extern IStream SHCreateMemStream(byte[] content, int length);

        [DllImport("urlmon.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void CreateUri(string text, uint flags, IntPtr reserved, out IntPtr uri);

        [StructLayout(LayoutKind.Sequential)]
        private struct PackageSettings
        {
            public int ForceZip32;
            public IntPtr HashMethod;
        }

        [ComImport, Guid("beb94909-e451-438b-b5a7-d79e767b75d8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAppxFactory
        {
            void CreatePackageWriter(IStream output, ref PackageSettings settings, out IAppxPackageWriter writer);
        }

        [ComImport, Guid("9099e33b-246f-41e4-881a-008eb613f858"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAppxPackageWriter
        {
            void AddPayloadFile([MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string type, int compression, IStream content);
            void Close(IStream manifest);
        }
    }
}
