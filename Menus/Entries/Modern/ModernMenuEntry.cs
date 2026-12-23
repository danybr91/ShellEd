namespace ShellEd
{
    public sealed class ModernMenuEntry : MenuEntry, IModernPlacement
    {
        internal ModernMenuEntry(string package, string verb, string itemType, string classId, string family = null)
        {
            Package = package;
            Family = family;
            placement = ModernMenuPreferences.ReadPlacement(family);
            Name = verb;
            ItemType = itemType;
            ClassId = classId;
            Origin = package;
            Verb = classId;
        }

        private ModernPlacement placement;

        public string Package { get; }
        internal string Family { get; }
        string IModernPlacement.Family => Family;
        ModernPlacement IModernPlacement.Placement
        {
            get => placement;
            set => placement = value;
        }
        public string ItemType { get; }
        public string ClassId { get; }

        public override bool IsFromOtherApp => true;
        public override bool CanEdit => false;
        public override bool CanShowHide => false;
        public override bool CanMove => false;
        public override bool CanReorder => false;

        internal bool Matches(MenuEditorMode mode, bool desktop, string extension)
        {
            bool Is(string value) => string.Equals(ItemType, value, System.StringComparison.OrdinalIgnoreCase);
            if (mode == MenuEditorMode.Background)
            {
                // El Escritorio también muestra las extensiones del fondo de las carpetas.
                return Is(@"Directory\Background") || (desktop && Is("DesktopBackground"));
            }

            if (mode == MenuEditorMode.Folder)
            {
                return Is("Directory") || Is("Folder") || Is("AllFileSystemObjects");
            }

            return Is("*") || Is("AllFileSystemObjects") || (extension != null && Is(extension));
        }
    }
}
