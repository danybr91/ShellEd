using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ShellEd
{
    /// <summary>Recuadro que avisa de que el certificado o las entradas del menú moderno son de una versión anterior de ShellEd.</summary>
    public partial class RenewalNotice : UserControl
    {
        public RenewalNotice()
        {
            InitializeComponent();
        }

        /// <summary>Se ha pulsado «Renovar certificado» o «Actualizar entradas».</summary>
        public event EventHandler Renew;

        /// <summary>En una franja ancha, con el botón a la derecha del texto y otro para cerrarla.</summary>
        public bool IsBar
        {
            get => CloseButton.Visibility == Visibility.Visible;
            set
            {
                CloseButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                Grid.SetColumn(RenewButton, value ? 2 : 1);
                Grid.SetRow(RenewButton, value ? 0 : 1);
                RenewButton.Margin = value ? new Thickness(16, 0, 0, 0) : new Thickness(0, 10, 0, 0);
            }
        }

        /// <summary>Lo que faltaba por hacer la última vez que se mostró.</summary>
        internal ModernRenewal Renewal { get; private set; }

        /// <summary>Muestra lo que falta por hacer, o se oculta si no falta nada.</summary>
        internal void Show(ModernRenewal renewal)
        {
            Renewal = renewal;
            if (renewal == ModernRenewal.Entries)
            {
                Heading.Text = "Termina de actualizar tus entradas";
                Explanation.Text = "El certificado ya está al día, pero alguna entrada del menú moderno sigue con el paquete anterior. No hace falta permiso de administrador.";
                RenewButton.Content = "Actualizar entradas";
                AutomationProperties.SetName(this, "Aviso: termina de actualizar tus entradas");
            }
            Visibility = renewal == ModernRenewal.None ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Renew_Click(object sender, RoutedEventArgs e) => Renew?.Invoke(this, EventArgs.Empty);

        private void Close_Click(object sender, RoutedEventArgs e) => Visibility = Visibility.Collapsed;
    }
}