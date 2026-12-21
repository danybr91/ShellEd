using Microsoft.Win32;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ShellEd
{
    /// <summary>Recoge los datos necesarios para crear o editar una entrada.</summary>
    public partial class EntryDialog : Window
    {
        public EntryDialog(MenuEntry entry)
            : this(entry, entry != null)
        {
        }

        public EntryDialog(MenuEntry entry, bool isEditing)
        {
            InitializeComponent();
            IsEditing = isEditing;
            Draft = CopyEntry(entry);
            Draft.PropertyChanged += Draft_PropertyChanged;
            DataContext = this;
            UpdateCommandFields();
            UpdateCommandValidationMessage();
        }

        public bool IsEditing { get; private set; }

        public string Heading
        {
            get { return IsEditing ? "Editar elemento" : "Añadir elemento"; }
        }

        public MenuEntry Draft { get; private set; }

        public MenuEntry Entry { get; private set; }

        private void Draft_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MenuEntry.Icon))
            {
                Draft.IsIconExplicitlyCleared = String.IsNullOrWhiteSpace(Draft.Icon);
                if (Draft.IsIconExplicitlyCleared)
                {
                    Draft.DisplayIcon = null;
                }
            }
        }

        private void IconPath_LostFocus(object sender, RoutedEventArgs e)
        {
            Draft.DisplayIcon = null;
            ShellDisplayResolver.LoadIconAsync(Draft);
        }

        private void BrowseExecutable_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog
            {
                Filter = "Programas (*.exe)|*.exe|Todos los archivos (*.*)|*.*",
                CheckFileExists = true
            };

            if (dialog.ShowDialog(this) == true)
            {
                Draft.Executable = dialog.FileName;
                Draft.Icon = dialog.FileName;
                ShellDisplayResolver.LoadIconAsync(Draft);
                UpdateCommandValidationMessage();
            }
        }

        private void CommandField_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateCommandValidationMessage();
        }

        private void EntryDialog_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
            {
                return;
            }

            CommandSyntaxTextBox editor = e.OriginalSource as CommandSyntaxTextBox;
            if (editor == null)
            {
                editor = Keyboard.FocusedElement as CommandSyntaxTextBox;
            }

            if (editor == null)
            {
                return;
            }

            if (e.Key == Key.Z)
            {
                editor.UndoTextChange();
                e.Handled = true;
            }
            else if (e.Key == Key.Y)
            {
                editor.RedoTextChange();
                e.Handled = true;
            }
        }

        private void UpdateCommandValidationMessage()
        {
            if (CommandValidationText == null)
            {
                return;
            }

            if (Draft.Kind != MenuEntryKind.Command)
            {
                CommandValidationPanel.Visibility = Visibility.Collapsed;
                return;
            }

            string error = CommandValidationService.GetWarning(Draft);
            bool isValid = error == null;
            CommandValidationPanel.Background = isValid
                ? new SolidColorBrush(Color.FromRgb(234, 247, 238))
                : new SolidColorBrush(Color.FromRgb(255, 247, 230));
            CommandValidationPanel.BorderBrush = isValid
                ? new SolidColorBrush(Color.FromRgb(169, 214, 181))
                : new SolidColorBrush(Color.FromRgb(240, 181, 90));
            CommandValidationIcon.Background = isValid
                ? new SolidColorBrush(Color.FromRgb(45, 125, 70))
                : new SolidColorBrush(Color.FromRgb(181, 71, 8));
            CommandValidationSymbol.Text = isValid ? "✓" : "!";
            CommandValidationText.Foreground = isValid
                ? new SolidColorBrush(Color.FromRgb(37, 92, 53))
                : new SolidColorBrush(Color.FromRgb(122, 46, 14));
            CommandValidationText.Text = isValid
                ? "No se detectan problemas en la ruta ni en los parámetros."
                : error;
            CommandValidationPanel.Visibility = Visibility.Visible;
        }

        private void PreviewCommand_Click(object sender, RoutedEventArgs e)
        {
            CommandPreviewDialog dialog = new CommandPreviewDialog(Draft) { Owner = this };
            dialog.ShowDialog();
        }

        private void BrowseIcon_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog
            {
                Filter = "Iconos (*.ico;*.dll;*.exe)|*.ico;*.dll;*.exe|Todos los archivos (*.*)|*.*",
                CheckFileExists = true
            };

            if (dialog.ShowDialog(this) == true)
            {
                Draft.Icon = dialog.FileName;
                Draft.DisplayIcon = null;
                ShellDisplayResolver.LoadIconAsync(Draft);
            }
        }

        private void ClearIcon_Click(object sender, RoutedEventArgs e)
        {
            Draft.IsIconExplicitlyCleared = true;
            Draft.Icon = String.Empty;
            Draft.DisplayIcon = null;
            ShellDisplayResolver.LoadIconAsync(Draft);
        }

        private void Accept_Click(object sender, RoutedEventArgs e)
        {
            NameBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            ExecutableBox.GetBindingExpression(CommandSyntaxTextBox.TextProperty)?.UpdateSource();
            ParametersBox.GetBindingExpression(CommandSyntaxTextBox.TextProperty)?.UpdateSource();
            IconBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

            string validationError = ValidateDraft();
            if (validationError != null)
            {
                MessageBox.Show(this, validationError, "Revisa el elemento", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            Entry = Draft;
            DialogResult = true;
        }

        private void UpdateCommandFields()
        {
            CommandFields.Visibility = Draft.Kind == MenuEntryKind.Command ? Visibility.Visible : Visibility.Collapsed;
        }

        private string ValidateDraft()
        {
            if (String.IsNullOrWhiteSpace(Draft.Name))
            {
                NameBox.Focus();
                return "Escribe el nombre que se mostrará en el menú.";
            }

            if (Draft.Kind == MenuEntryKind.Command && String.IsNullOrWhiteSpace(Draft.Executable)
                && Draft.RegistryMetadata == null)
            {
                ExecutableBox.Focus();
                return "Selecciona o escribe el ejecutable del comando.";
            }

            if (Draft.Kind == MenuEntryKind.Command && Draft.Children.Any())
            {
                return "Este menú contiene subelementos. Elimínalos antes de cambiarlo a una entrada de comando.";
            }

            return null;
        }

        private static MenuEntry CopyEntry(MenuEntry source)
        {
            MenuEntry copy = new RegistryMenuEntry
            {
                Name = source?.Name,
                Kind = source?.Kind ?? MenuEntryKind.Command,
                Executable = source?.Executable,
                Parameters = source?.Parameters ?? "%v",
                Icon = source?.Icon,
                DisplayIcon = source?.DisplayIcon,
                IsIconExplicitlyCleared = source?.IsIconExplicitlyCleared ?? false,
                RegistryMetadata = source?.RegistryMetadata?.Clone(),
                IsExtended = source?.IsExtended ?? false,
                HasSubCommands = source is RegistryMenuEntry registry && registry.HasSubCommands,
                NewEntryScope = source?.NewEntryScope
            };

            if (source != null)
            {
                foreach (MenuEntry child in source.Children)
                {
                    copy.Children.Add(CopyEntry(child));
                }
            }

            return copy;
        }
    }
}
