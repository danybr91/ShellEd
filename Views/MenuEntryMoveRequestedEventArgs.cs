using System;

namespace ShellEd
{
    /// <summary>Describe el movimiento solicitado al soltar una entrada del menú.</summary>
    public sealed class MenuEntryMoveRequestedEventArgs : EventArgs
    {
        public MenuEntryMoveRequestedEventArgs(MenuEntry source, MenuEntry target, bool isBelow)
        {
            Source = source;
            Target = target;
            IsBelow = isBelow;
        }

        public MenuEntry Source { get; private set; }
        public MenuEntry Target { get; private set; }
        public bool IsBelow { get; private set; }
    }
}
