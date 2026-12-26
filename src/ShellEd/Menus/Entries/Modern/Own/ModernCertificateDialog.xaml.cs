using System;
using System.Collections.Generic;
using System.Windows;

namespace ShellEd
{
    /// <summary>Explica para qué sirve el certificado del menú moderno y permite instalarlo.</summary>
    public partial class ModernCertificateDialog : Window
    {
        private readonly ModernMenuService service;

        internal ModernCertificateDialog(ModernMenuService service)
        {
            this.service = service;
            InitializeComponent();
        }

        /// <summary>Comprueba que se pueden agregar entradas y, si falta el certificado, lo propone.</summary>
        internal static bool Ensure(Window owner, ModernMenuService service)
        {
            return service.GetCertificateState() != ModernCertificateState.Missing
                || new ModernCertificateDialog(service) { Owner = owner }.ShowDialog() == true;
        }

        /// <summary>Instala el certificado o lo renueva. Devuelve falso si se cancela o no se puede.</summary>
        internal static bool Install(Window owner, ModernMenuService service)
        {
            IList<string> errors = Array.Empty<string>();
            if (!Change(owner, () => ProgressDialog.Run(owner, "Preparando el certificado y los huecos del menú moderno. Al terminar, Windows pedirá permiso de administrador.",
                (progress, cancellation) => errors = service.InstallCertificate(progress, cancellation), true))) return false;
            ShowErrors(owner, errors);
            return true;
        }

        /// <summary>Lo que ofrece el aviso: renovar el certificado o, si ya es el actual, solo actualizar las entradas que faltan.</summary>
        internal static void Renew(Window owner, ModernMenuService service)
        {
            if (service.GetRenewal() != ModernRenewal.Entries)
            {
                Install(owner, service);
                return;
            }

            IList<string> errors = Array.Empty<string>();
            if (Change(owner, () => ProgressDialog.Run(owner, "Actualizando las entradas del menú moderno…", () => errors = service.UpdatePendingEntries()))) ShowErrors(owner, errors);
        }

        private static void ShowErrors(Window owner, IList<string> errors)
        {
            if (errors.Count == 0) return;
            MessageDialog.Show(owner, "El certificado está instalado, pero no se han podido actualizar todas las entradas que ya tenías. "
                + "Conservan su paquete anterior.\n\n" + string.Join("\n", errors), "Certificado de ShellEd",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        internal static bool Remove(Window owner, ModernMenuService service)
        {
            return MessageDialog.Show(owner,
                "Las entradas que ya tienes en el menú moderno seguirán ahí y podrás editarlas o quitarlas, pero no podrás añadir otras "
                + "hasta que vuelvas a instalar el certificado.\n\nWindows pedirá permiso de administrador. ¿Quieres quitarlo?",
                "Quitar el certificado", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes
                && Change(owner, () => ProgressDialog.Run(owner, "Quitando el certificado…", service.RemoveCertificate));
        }

        private static bool Change(Window owner, Action change)
        {
            try
            {
                change();
                return true;
            }
            catch (OperationCanceledException)
            {
                // Se canceló, o se rechazó el permiso de Windows: todo sigue como estaba.
                return false;
            }
            catch (Exception error)
            {
                MessageDialog.Show(owner, "No se pudo cambiar el certificado.\n\n" + error.Message, "Certificado de ShellEd",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private void Install_Click(object sender, RoutedEventArgs e)
        {
            if (Install(this, service)) DialogResult = true;
        }
    }
}
