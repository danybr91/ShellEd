namespace ShellEd
{
    public sealed partial class WindowsMenuEntry : MenuEntry
    {
        public override bool CanEdit => false;
        public override bool CanShowHide => false;
        public override bool CanMove => false;
        public override bool CanReorder => false;

    }
}
