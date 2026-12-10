using Microsoft.Win32;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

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
                UpdateCommandValidationMessage();
            }
        }

        private void CommandField_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateCommandValidationMessage();
        }

        private void UpdateCommandValidationMessage()
        {
            if (CommandValidationText == null)
            {
                return;
            }

            string error = CommandValidationService.GetWarning(Draft);
            CommandValidationText.Text = error ?? String.Empty;
            CommandValidationPanel.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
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
            }
        }

        private void Accept_Click(object sender, RoutedEventArgs e)
        {
            NameBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            ExecutableBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            ParametersBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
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
            MenuEntry copy = new MenuEntry
            {
                Name = source?.Name,
                Kind = source?.Kind ?? MenuEntryKind.Command,
                Executable = source?.Executable,
                Parameters = source?.Parameters ?? "%v",
                Icon = source?.Icon,
                DisplayIcon = source?.DisplayIcon,
                RegistryMetadata = source?.RegistryMetadata?.Clone(),
                IsExtended = source?.IsExtended ?? false,
                IsReadOnly = source?.IsReadOnly ?? false,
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
