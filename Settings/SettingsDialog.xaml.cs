using System.Windows;

namespace ShellEd
{
    /// <summary>Permite modificar las opciones generales de ShellEd.</summary>
    public partial class SettingsDialog : Window
    {
        private readonly ModernMenuService modernMenu;

        /// <param name="modernMenu">Menú moderno, o null si esta versión de Windows no lo tiene.</param>
        internal SettingsDialog(bool showPreviewIcons, ModernMenuService modernMenu)
        {
            this.modernMenu = modernMenu;
            InitializeComponent();
            ShowPreviewIconsCheckBox.IsChecked = showPreviewIcons;
            if (modernMenu == null) ModernMenuSection.Visibility = Visibility.Collapsed;
            else
            {
                UpdateCertificate();
                int used = modernMenu.GetUsedCount();
                SlotUsage.Text = $"{used} de {ModernMenuSlots.Count} huecos usados";
                SlotUsageBar.Maximum = ModernMenuSlots.Count;
                SlotUsageBar.Value = used;
            }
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
            InstallCertificateButton.Visibility = state == ModernCertificateState.Valid ? Visibility.Collapsed : Visibility.Visible;
            RemoveCertificateButton.Visibility = hasCertificate ? Visibility.Visible : Visibility.Collapsed;
        }

        private void InstallCertificate_Click(object sender, RoutedEventArgs e)
        {
            if (modernMenu.HasAnyCertificate()) ModernCertificateDialog.Install(this, modernMenu);
            else ModernCertificateDialog.Ensure(this, modernMenu);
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
