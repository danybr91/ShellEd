using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using Microsoft.Win32;

namespace ShellEd
{
    public enum MenuEntryKind
    {
        Command,
        Menu
    }

    public enum MenuEditorMode
    {
        File,
        Folder,
        Background,
        Extended
    }

    public enum MenuEntryRegistrySource
    {
        New,
        CurrentUser,
        LocalMachine,
        Merged,
        LegacyShellEd
    }

    public sealed class MenuEntryRegistryMetadata
    {
        public MenuEntryRegistryMetadata()
        {
            Locations = new List<MenuEntryRegistryLocation>();
        }

        public List<MenuEntryRegistryLocation> Locations { get; private set; }

        public MenuEntryRegistryMetadata Clone()
        {
            MenuEntryRegistryMetadata clone = new MenuEntryRegistryMetadata();
            foreach (MenuEntryRegistryLocation location in Locations)
            {
                clone.Locations.Add(location.Clone());
            }

            return clone;
        }
    }

    public sealed class MenuEntryRegistryLocation
    {
        public string RegistryRoot { get; set; }
        public string ScopePath { get; set; }
        public string KeyName { get; set; }
        public string Identity { get { return RegistryRoot + "\\" + ScopePath + "\\" + KeyName; } }
        public MenuEntryRegistrySource Source { get; set; }
        public bool HasCurrentUser { get; set; }
        public bool HasLocalMachine { get; set; }
        public bool IsExtended { get; set; }
        public bool IsLegacyShellEd { get; set; }
        public MenuEntryKind OriginalKind { get; set; }
        public string OriginalName { get; set; }
        public string ResolvedOriginalName { get; set; }
        public string OriginalExecutable { get; set; }
        public string OriginalParameters { get; set; }
        public string OriginalIcon { get; set; }
        public List<string> OriginalChildren { get; set; }
        public MenuRegistryKeySnapshot Snapshot { get; set; }

        public MenuEntryRegistryLocation Clone()
        {
            return new MenuEntryRegistryLocation
            {
                RegistryRoot = RegistryRoot,
                ScopePath = ScopePath,
                KeyName = KeyName,
                Source = Source,
                HasCurrentUser = HasCurrentUser,
                HasLocalMachine = HasLocalMachine,
                IsExtended = IsExtended,
                IsLegacyShellEd = IsLegacyShellEd,
                OriginalKind = OriginalKind,
                OriginalName = OriginalName,
                ResolvedOriginalName = ResolvedOriginalName,
                OriginalExecutable = OriginalExecutable,
                OriginalParameters = OriginalParameters,
                OriginalIcon = OriginalIcon,
                OriginalChildren = OriginalChildren == null ? new List<string>() : new List<string>(OriginalChildren),
                Snapshot = Snapshot?.Clone()
            };
        }
    }

    public sealed class MenuRegistryKeySnapshot
    {
        public MenuRegistryKeySnapshot()
        {
            Values = new Dictionary<string, MenuRegistryValueSnapshot>(System.StringComparer.OrdinalIgnoreCase);
            SubKeys = new Dictionary<string, MenuRegistryKeySnapshot>(System.StringComparer.OrdinalIgnoreCase);
        }

        public Dictionary<string, MenuRegistryValueSnapshot> Values { get; private set; }
        public Dictionary<string, MenuRegistryKeySnapshot> SubKeys { get; private set; }

        public MenuRegistryKeySnapshot Clone()
        {
            MenuRegistryKeySnapshot clone = new MenuRegistryKeySnapshot();
            foreach (KeyValuePair<string, MenuRegistryValueSnapshot> value in Values)
            {
                clone.Values.Add(value.Key, value.Value.Clone());
            }

            foreach (KeyValuePair<string, MenuRegistryKeySnapshot> subKey in SubKeys)
            {
                clone.SubKeys.Add(subKey.Key, subKey.Value.Clone());
            }

            return clone;
        }
    }

    public sealed class MenuRegistryValueSnapshot
    {
        public object Value { get; set; }
        public RegistryValueKind Kind { get; set; }

        public MenuRegistryValueSnapshot Clone()
        {
            object value = Value;
            if (value is byte[] bytes)
            {
                value = (byte[])bytes.Clone();
            }
            else if (value is string[] strings)
            {
                value = (string[])strings.Clone();
            }

            return new MenuRegistryValueSnapshot { Value = value, Kind = Kind };
        }
    }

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
