using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ShellEd
{
    /// <summary>Mensaje que sigue el tema de ShellEd. El de Windows siempre es claro.</summary>
    public partial class MessageDialog : Window
    {
        private MessageBoxResult result;

        internal MessageDialog(string message, string title, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult defaultResult)
        {
            InitializeComponent();
            Title = title;
            Message.Text = message;
            SetSymbol(image);

            (string Text, MessageBoxResult Result)[] choices = buttons switch
            {
                MessageBoxButton.YesNo => new[] { ("Sí", MessageBoxResult.Yes), ("No", MessageBoxResult.No) },
                MessageBoxButton.YesNoCancel => new[] { ("Sí", MessageBoxResult.Yes), ("No", MessageBoxResult.No), ("Cancelar", MessageBoxResult.Cancel) },
                MessageBoxButton.OKCancel => new[] { ("Aceptar", MessageBoxResult.OK), ("Cancelar", MessageBoxResult.Cancel) },
                _ => new[] { ("Aceptar", MessageBoxResult.OK) }
            };
            // Cerrar la ventana equivale a la última opción, que nunca hace nada.
            result = choices[^1].Result;
            if (defaultResult == MessageBoxResult.None) defaultResult = choices[0].Result;
            foreach ((string text, MessageBoxResult choice) in choices)
            {
                var button = new Button
                {
                    Content = text, MinWidth = 84, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0),
                    IsDefault = choice == defaultResult, IsCancel = choice == result
                };
                button.Click += (sender, e) =>
                {
                    result = choice;
                    Close();
                };
                Buttons.Children.Add(button);
                if (button.IsDefault) FocusManager.SetFocusedElement(this, button);
            }
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (sender, e) => Clipboard.SetText(Title + "\n\n" + message)));
        }

        /// <summary>Muestra un mensaje y espera la respuesta.</summary>
        public static MessageBoxResult Show(Window owner, string message, string title, MessageBoxButton buttons = MessageBoxButton.OK,
            MessageBoxImage image = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None)
        {
            var dialog = new MessageDialog(message, title, buttons, image, defaultResult);
            if (owner?.IsVisible == true) dialog.Owner = owner;
            else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (image is MessageBoxImage.Warning or MessageBoxImage.Error) SystemSounds.Exclamation.Play();
            dialog.ShowDialog();
            return dialog.result;
        }

        private void SetSymbol(MessageBoxImage image)
        {
            (string text, string color) = image switch
            {
                MessageBoxImage.Error => ("\uEA39", "DangerInk"),
                MessageBoxImage.Warning => ("\uE7BA", "WarningInk"),
                MessageBoxImage.Question => ("\uE9CE", "AccentLine"),
                MessageBoxImage.Information => ("\uE946", "AccentLine"),
                _ => (null, "Ink")
            };
            Symbol.Text = text;
            Symbol.SetResourceReference(TextBlock.ForegroundProperty, color);
            if (text == null) Symbol.Visibility = Visibility.Collapsed;
        }
    }
}
