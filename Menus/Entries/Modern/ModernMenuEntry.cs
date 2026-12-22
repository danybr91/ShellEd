namespace ShellEd
{
    public sealed class ModernMenuEntry : MenuEntry
    {
        internal ModernMenuEntry(string package, string verb, string itemType, string classId)
        {
            Package = package;
            Name = verb;
            ItemType = itemType;
            ClassId = classId;
            Origin = package;
            Verb = classId;
        }

        public string Package { get; }
        public string ItemType { get; }
        public string ClassId { get; }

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
