using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace ShellEd
{
    /// <summary>Representa una entrada, comando o submenú, en el editor de menús.</summary>
    public sealed class MenuEntry : INotifyPropertyChanged
    {
        private string name;
        private string executable;
        private string parameters;
        private string icon;
        private MenuEntryKind kind;
        private bool isExtended;
        private ImageSource displayIcon;
        private string shortcutText;
        private bool isEnabled = true;
        private bool isDropTarget;
        private bool dropIndicatorIsBelow;

        public MenuEntry()
        {
            Children = new ObservableCollection<MenuEntry>();
            Kind = MenuEntryKind.Command;
            Parameters = "%v";
        }

        public string Name
        {
            get { return name; }
            set { SetField(ref name, value); }
        }

        public string Executable
        {
            get { return executable; }
            set { SetField(ref executable, value); }
        }

        public string Parameters
        {
            get { return parameters; }
            set { SetField(ref parameters, value); }
        }

        public string Icon
        {
            get { return icon; }
            set { SetField(ref icon, value); }
        }

        public bool IsIconExplicitlyCleared { get; set; }

        public ImageSource DisplayIcon
        {
            get { return displayIcon; }
            set { SetField(ref displayIcon, value); }
        }

        public string ShortcutText
        {
            get { return shortcutText; }
            set { SetField(ref shortcutText, value); }
        }

        public bool IsEnabled
        {
            get { return isEnabled; }
            set { SetField(ref isEnabled, value); }
        }

        public bool IsDropTarget
        {
            get { return isDropTarget; }
            set { SetField(ref isDropTarget, value); }
        }

        public bool DropIndicatorIsBelow
        {
            get { return dropIndicatorIsBelow; }
            set { SetField(ref dropIndicatorIsBelow, value); }
        }

        public MenuEntryKind Kind
        {
            get { return kind; }
            set { SetField(ref kind, value); }
        }

        public ObservableCollection<MenuEntry> Children { get; private set; }

        public MenuEntryRegistryMetadata RegistryMetadata { get; set; }

        public bool IsExtended
        {
            get { return isExtended; }
            set { SetField(ref isExtended, value); }
        }

        public bool IsReadOnly { get; set; }

        public string NewEntryScope { get; set; }

        public bool IsSeparator { get; set; }

        public bool IsMenu
        {
            get { return Kind == MenuEntryKind.Menu; }
        }

        public string KindLabel
        {
            get { return Kind == MenuEntryKind.Menu ? "Menú" : "Entrada"; }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void SetField<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
        {
            if (Equals(field, value))
            {
                return;
            }

            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            if (propertyName == nameof(Kind))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(KindLabel)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsMenu)));
            }
        }
    }
}
