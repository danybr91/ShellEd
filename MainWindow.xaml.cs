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
            askPendingChanges = message => MessageDialog.Show(this, message, "Cambios sin guardar", MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning, MessageBoxResult.Yes, "Guardar", "Deshacer cambios", "Cancelar");
            confirmOverwrite = message => MessageDialog.Show(this, message, "Guardar menú", MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
            InitializeComponent();
            PreviewMenuControl.CanDrag = CanDrag;
            PreviewMenuControl.CanDrop = drop => PlanDrop(drop) != null;
            PreviewMenuControl.DropChanged += PreviewMenuControl_DropChanged;
            SelectHistory();
            showPreviewIcons = AppSettingsStore.LoadShowPreviewIcons();
            DataContext = this;

            RegistryMenuEntry.ForgetRemoved();
            foreach (MenuEditorMode mode in Enum.GetValues(typeof(MenuEditorMode))) entriesByMode[mode] = new ObservableCollection<MenuEntry>();
            try
            {
                foreach (var (mode, entries) in RegistryMenuEntry.LoadAll(null)) entriesByMode[mode] = entries;
            }
            catch (Exception error)
            {
                StatusText = "No se pudo leer el menú clásico: " + error.Message;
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
