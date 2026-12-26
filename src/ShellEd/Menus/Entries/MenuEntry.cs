using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace ShellEd
{
    /// <summary>Representa una entrada, comando o submenú, en el editor de menús.</summary>
    public abstract class MenuEntry : IMenuEntry, INotifyPropertyChanged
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
        private DropPosition? dropPosition;
        private bool isIndented;
        private bool isPending;
        private bool isSubmenuOpen;
        private string saveError;
        private string scopeTag;
        private string scopeTagNote;

        public MenuEntry()
        {
            Children = new ObservableCollection<MenuEntry>();
            Children.CollectionChanged += (sender, e) => OnPropertyChanged(nameof(IsEmptyMenu));
            Kind = MenuEntryKind.Command;
            Parameters = "\"%v\"";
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

        /// <summary>Dónde caería lo que se está arrastrando sobre esta entrada, o null.</summary>
        public DropPosition? DropPosition
        {
            get { return dropPosition; }
            set { SetField(ref dropPosition, value); }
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

        public string? Origin { get; set; }

        public string? Verb { get; set; }

        public bool IsDefault { get; set; }

        public CommandVisibility? VisibilitySetting { get; set; }

        public string NewEntryScope { get; set; }

        public bool IsSeparator { get; set; }

        public bool IsMenu
        {
            get { return Kind == MenuEntryKind.Menu; }
        }

        /// <summary>Menú sin elementos: se puede guardar, pero no sale en el menú de Windows hasta que tenga alguno.</summary>
        public bool IsEmptyMenu
        {
            get { return CanEdit && IsMenu && Children.Count == 0 && !MenuEntryValidator.HasReadOnlyChildren(this); }
        }

        public string KindLabel
        {
            get { return Kind == MenuEntryKind.Menu ? "Menú" : "Entrada"; }
        }

        /// <summary>Identificador que se muestra junto a la entrada, o null si no tiene.</summary>
        public virtual string Badge => null;

        /// <summary>Extensión a la que se limita, para mostrarla junto a la entrada, o null si sale en todos los archivos.</summary>
        public string ScopeTag
        {
            get { return scopeTag; }
            private set { SetField(ref scopeTag, value); }
        }

        /// <summary>Lo que significa la extensión que se muestra, con todas si son varias.</summary>
        public string ScopeTagNote
        {
            get { return scopeTagNote; }
            private set { SetField(ref scopeTagNote, value); }
        }

        /// <summary>Cuándo se creó con ShellEd, o null si no se sabe.</summary>
        internal System.DateTime? Created { get; set; }

        internal void SetScopeTag(string text, string note)
        {
            ScopeTag = text;
            ScopeTagNote = note;
        }

        /// <summary>Entrada de otra aplicación del menú moderno: solo se elige dónde sale.</summary>
        public virtual bool IsFromOtherApp => false;

        /// <summary>Indica si se puede elegir en la vista previa.</summary>
        public virtual bool IsSelectable => !IsSeparator;

        /// <summary>Indica si responde al ratón y al teclado en la vista previa.</summary>
        public virtual bool IsInteractive => IsSelectable;

        /// <summary>Tiene su submenú flotante abierto en la vista previa.</summary>
        public bool IsSubmenuOpen
        {
            get { return isSubmenuOpen; }
            set { SetField(ref isSubmenuOpen, value); }
        }

        /// <summary>Está dentro de un grupo de la vista previa del menú moderno.</summary>
        public bool IsIndented
        {
            get { return isIndented; }
            set { SetField(ref isIndented, value); }
        }

        /// <summary>Tiene cambios sin guardar, suyos o de algún elemento que contenga.</summary>
        public bool IsPending
        {
            get { return isPending; }
            set { SetField(ref isPending, value); }
        }

        /// <summary>Motivo por el que no se pudo guardar, o null.</summary>
        public string SaveError
        {
            get { return saveError; }
            set
            {
                SetField(ref saveError, value);
                OnPropertyChanged(nameof(PendingNote));
            }
        }

        public string PendingNote
        {
            get { return saveError == null ? "Tiene cambios sin guardar" : "No se pudo guardar: " + saveError; }
        }

        public abstract bool CanEdit { get; }
        public abstract bool CanShowHide { get; }
        public abstract bool CanMove { get; }
        public abstract bool CanReorder { get; }

        internal T CopyPresentationTo<T>(T target) where T : MenuEntry
        {
            target.Name = Name;
            target.Kind = Kind;
            target.DisplayIcon = DisplayIcon;
            target.ShortcutText = ShortcutText;
            target.IsEnabled = IsEnabled;
            target.IsDefault = IsDefault;
            target.Verb = Verb;
            target.IsSeparator = IsSeparator;
            target.IsExtended = IsExtended;
            foreach (var child in Children)
            {
                target.Children.Add(child);
            }
            return target;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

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
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEmptyMenu)));
            }
        }
    }
}
