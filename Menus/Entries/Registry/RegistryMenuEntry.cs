namespace ShellEd
{
    public sealed partial class RegistryMenuEntry : MenuEntry
    {
        internal bool HasSubCommands { get; set; }

        public override bool CanEdit => !HasSubCommands && !IsSeparator;
        public override bool CanShowHide => CanEdit;
        public override bool CanMove => CanEdit;
        public override bool CanReorder => CanEdit;

    }
}
