using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace ShellEd
{
    /// <summary>Firma un paquete con las funciones de Windows, sin necesitar sus herramientas de desarrollo.</summary>
    internal static class PackageSigner
    {
        private const uint Sha256 = 0x800c;
        private const uint SubjectFile = 1;
        private const uint CertificateStore = 2;
        private const uint PolicyChain = 8;

        public static void Sign(string path, X509Certificate2 certificate)
        {
            using var memory = new NativeMemory();
            IntPtr context = memory.Add(IntPtr.Zero);
            IntPtr subject = memory.Add(new SignerSubject
            {
                Size = Marshal.SizeOf<SignerSubject>(),
                Index = memory.Add(0),
                Choice = SubjectFile,
                Info = memory.Add(new SignerFile { Size = Marshal.SizeOf<SignerFile>(), Name = memory.AddText(path) })
            });
            IntPtr signer = memory.Add(new SignerCertificate
            {
                Size = Marshal.SizeOf<SignerCertificate>(),
                Choice = CertificateStore,
                Info = memory.Add(new SignerStore { Size = Marshal.SizeOf<SignerStore>(), Certificate = certificate.Handle, Policy = PolicyChain })
            });
            IntPtr signature = memory.Add(new SignerSignature { Size = Marshal.SizeOf<SignerSignature>(), Algorithm = Sha256 });
            // Los paquetes necesitan recibir otra vez los mismos datos de la firma.
            IntPtr package = memory.Add(new PackageData
            {
                Parameters = memory.Add(new SignerParameters { Subject = subject, Certificate = signer, Signature = signature, Context = context })
            });

            int result = SignerSignEx2(0, subject, signer, signature, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                package, context, IntPtr.Zero, IntPtr.Zero);
            IntPtr state = Marshal.PtrToStructure<PackageData>(package).State;
            if (state != IntPtr.Zero) Marshal.Release(state);
            IntPtr created = Marshal.ReadIntPtr(context);
            if (created != IntPtr.Zero) SignerFreeSignerContext(created);
            GC.KeepAlive(certificate);
            Marshal.ThrowExceptionForHR(result);
        }

        [DllImport("mssign32.dll")]
        private static extern int SignerSignEx2(uint flags, IntPtr subject, IntPtr certificate, IntPtr signature, IntPtr provider,
            uint timestampFlags, IntPtr timestampAlgorithm, IntPtr timestampUrl, IntPtr request, IntPtr packageData, IntPtr context,
            IntPtr policy, IntPtr reserved);

        [DllImport("mssign32.dll")]
        private static extern int SignerFreeSignerContext(IntPtr context);

        private sealed class NativeMemory : IDisposable
        {
            private readonly List<IntPtr> blocks = new();

            public IntPtr Add<T>(T value) where T : struct
            {
                IntPtr block = Marshal.AllocHGlobal(Marshal.SizeOf<T>());
                blocks.Add(block);
                Marshal.StructureToPtr(value, block, false);
                return block;
            }

            public IntPtr AddText(string text)
            {
                IntPtr block = Marshal.StringToHGlobalUni(text);
                blocks.Add(block);
                return block;
            }

            public void Dispose() => blocks.ForEach(Marshal.FreeHGlobal);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SignerFile
        {
            public int Size;
            public IntPtr Name;
            public IntPtr File;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SignerSubject
        {
            public int Size;
            public IntPtr Index;
            public uint Choice;
            public IntPtr Info;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SignerStore
        {
            public int Size;
            public IntPtr Certificate;
            public uint Policy;
            public IntPtr Store;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SignerCertificate
        {
            public int Size;
            public uint Choice;
            public IntPtr Info;
            public IntPtr Window;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SignerSignature
        {
            public int Size;
            public uint Algorithm;
            public uint AttributeChoice;
            public IntPtr Attributes;
            public IntPtr Authenticated;
            public IntPtr Unauthenticated;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SignerParameters
        {
            public uint Flags;
            public IntPtr Subject;
            public IntPtr Certificate;
            public IntPtr Signature;
            public IntPtr Provider;
            public uint TimestampFlags;
            public IntPtr TimestampAlgorithm;
            public IntPtr TimestampUrl;
            public IntPtr Request;
            public IntPtr PackageData;
            public IntPtr Context;
            public IntPtr Policy;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PackageData
        {
            public IntPtr Parameters;
            public IntPtr State;
        }
    }
}
