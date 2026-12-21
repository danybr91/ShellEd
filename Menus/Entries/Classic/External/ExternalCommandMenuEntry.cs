namespace ShellEd
{
    public sealed partial class ExternalCommandMenuEntry : MenuEntry
    {
        internal ExternalCommandMenuEntry(MenuEntry source, CommandVisibility visibility)
        {
            source.CopyPresentationTo(this);
            Origin = source.Origin;
            VisibilitySetting = visibility;
            IsExtended = visibility.IsExtended;
        }

        public override bool CanEdit => false;
        public override bool CanShowHide => VisibilitySetting != null;
        public override bool CanMove => VisibilitySetting != null;
        public override bool CanReorder => false;

        internal void SetHidden(bool hidden) => VisibilitySetting.SetHidden(hidden);
        internal void SetExtended(bool extended)
        {
            VisibilitySetting.SetExtended(extended);
            IsExtended = extended;
        }
        internal void SetPosition(string? position) => VisibilitySetting.SetPosition(position);
    }
}
