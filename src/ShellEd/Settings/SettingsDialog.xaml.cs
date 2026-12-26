using System;
using System.Windows;

namespace ShellEd
{
    /// <summary>Permite modificar las opciones generales de ShellEd.</summary>
    public partial class SettingsDialog : Window
    {
        private readonly ModernMenuService modernMenu;
        private readonly Func<Window, AddedEntry> showAdded;

        /// <param name="modernMenu">Menú moderno, o null si esta versión de Windows no lo tiene.</param>
        /// <param name="showAdded">Muestra «Añadido con ShellEd» y devuelve la entrada a la que se quiere ir, o null.</param>
        internal SettingsDialog(bool showPreviewIcons, ModernMenuService modernMenu, Func<Window, AddedEntry> showAdded)
        {
            this.modernMenu = modernMenu;
            this.showAdded = showAdded;
            InitializeComponent();
            ShowPreviewIconsCheckBox.IsChecked = showPreviewIcons;
            if (modernMenu == null) ModernMenuSection.Visibility = Visibility.Collapsed;
            else
            {
                UpdateCertificate();
                UpdateUsage();
            }
        }

        /// <summary>Entrada a la que ir al cerrar, elegida en «Añadido con ShellEd».</summary>
        internal AddedEntry Target { get; private set; }

        private void UpdateUsage()
        {
            int used = modernMenu.GetUsedCount();
            SlotUsage.Text = $"{used} de {ModernMenuSlots.Count} huecos usados";
            SlotUsageBar.Maximum = ModernMenuSlots.Count;
            SlotUsageBar.Value = used;
        }

        private void Added_Click(object sender, RoutedEventArgs e)
        {
            Target = showAdded(this);
            if (modernMenu != null) UpdateUsage();
            if (Target != null) DialogResult = true;
        }

        public bool ShowPreviewIcons
        {
            get { return ShowPreviewIconsCheckBox.IsChecked == true; }
        }

        private void UpdateCertificate()
        {
            ModernCertificateState state = modernMenu.GetCertificateState();
            bool hasCertificate = modernMenu.HasAnyCertificate();
            CertificateStatus.Text = state switch
            {
                ModernCertificateState.Valid => $"Certificado instalado. Caduca el {modernMenu.FindCertificate().NotAfter:dd/MM/yyyy}.",
                ModernCertificateState.NearExpiry => $"El certificado caduca el {modernMenu.FindCertificate().NotAfter:dd/MM/yyyy}. "
                    + "Renuévalo para poder seguir añadiendo entradas.",
                _ when hasCertificate => "El certificado instalado ya no sirve para añadir entradas. Renuévalo para poder hacerlo.",
                _ => "El certificado de ShellEd solo hace falta para añadir entradas o recuperar las quitadas. "
                    + "Las que ya tienes siguen funcionando sin él, y puedes editarlas, ordenarlas o quitarlas."
            };
            InstallCertificateButton.Content = hasCertificate ? "Renovar certificado" : "Instalar certificado…";
            ModernRenewal renewal = modernMenu.GetRenewal();
            bool needsRenewal = renewal == ModernRenewal.Certificate;
            RenewalNotice.Show(renewal);
            CertificateStatus.Visibility = needsRenewal ? Visibility.Collapsed : Visibility.Visible;
            InstallCertificateButton.Visibility = needsRenewal || state == ModernCertificateState.Valid ? Visibility.Collapsed : Visibility.Visible;
            RemoveCertificateButton.Visibility = hasCertificate ? Visibility.Visible : Visibility.Collapsed;
        }

        private void InstallCertificate_Click(object sender, RoutedEventArgs e)
        {
            if (modernMenu.HasAnyCertificate()) ModernCertificateDialog.Install(this, modernMenu);
            else ModernCertificateDialog.Ensure(this, modernMenu);
            UpdateCertificate();
        }

        private void RenewalNotice_Renew(object sender, EventArgs e)
        {
            ModernCertificateDialog.Renew(this, modernMenu);
            UpdateCertificate();
        }

        private void RemoveCertificate_Click(object sender, RoutedEventArgs e)
        {
            ModernCertificateDialog.Remove(this, modernMenu);
            UpdateCertificate();
        }

        private void Accept_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }
    }
}
