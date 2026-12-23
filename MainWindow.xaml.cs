using System;
using System.Linq;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;

namespace ShellEd
{
    /// <summary>Coordina la edición, navegación y vista previa del menú contextual.</summary>
    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        public MainWindow()
        {
            UpdateWindowsMenu();
            isModernMenu = windowsUsesModern;
            saveGlobally = WindowsPrivileges.IsAdministrator();
            extensions = new ExtensionMenuEntry.Session();
            extensions.Changed += RefreshPreviewMenu;
            previewFilePath = GetInitialPreviewFile(previewFolderPath);
            if (!String.IsNullOrWhiteSpace(previewFilePath))
            {
                previewExtension = System.IO.Path.GetExtension(previewFilePath);
            }
            showSaveErrors = message => MessageDialog.Show(this, message, "Guardar", MessageBoxButton.OK, MessageBoxImage.Warning);
            InitializeComponent();
            undoRedoService.StateChanged += UndoRedoService_StateChanged;
            showPreviewIcons = AppSettingsStore.LoadShowPreviewIcons();
            DataContext = this;

            foreach (MenuEditorMode mode in Enum.GetValues(typeof(MenuEditorMode)))
            {
                try
                {
                    entriesByMode[mode] = new ObservableCollection<MenuEntry>(RegistryMenuEntry.Load(mode));
                }
                catch (Exception error)
                {
                    entriesByMode[mode] = new ObservableCollection<MenuEntry>();
                    StatusText = "No se pudo leer el menú de " + ContextName(mode) + ": " + error.Message;
                }
            }

            try
            {
                LoadModernEntries();
            }
            catch (Exception error)
            {
                StatusText = "No se pudieron leer las entradas del menú moderno: " + error.Message;
            }

            SetContextTarget(MenuEditorMode.File);
            Activated += (sender, e) =>
            {
                UpdateWindowsMenu();
                foreach (OwnModernMenuEntry entry in modernEntries.OfType<OwnModernMenuEntry>()) entry.UpdatePlacement();
                if (IsModernMenu) RefreshPreviewLocally();
                NotifyPlacement();
            };
        }
    }
}
