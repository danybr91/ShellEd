namespace ShellEd
{
    public sealed partial class ClassicExtensionMenuEntry : MenuEntry
    {
        internal ClassicExtensionMenuEntry(string path, string name, string scope, string classId, bool hidden)
        {
            Path = path;
            Name = name;
            Scope = scope;
            ClassId = classId;
            Hidden = Hide = hidden;
        }

        public string Path { get; }
        public string Scope { get; }
        public string ClassId { get; }
        public bool Hidden { get; }
        public bool Hide { get; set; }
        public bool Show
        {
            get => !Hide;
            set => Hide = !value;
        }

        public override bool CanEdit => false;
        public override bool CanShowHide => true;
        public override bool CanMove => false;
        public override bool CanReorder => false;

    }
}
