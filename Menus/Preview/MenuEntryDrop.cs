namespace ShellEd
{
    public enum DropPosition
    {
        Above,
        Inside,
        Below
    }

    /// <summary>Lo que pasaría al soltar una entrada en la vista previa.</summary>
    /// <param name="Target">Fila sobre la que se suelta, o null si es el menú entero.</param>
    /// <param name="Menu">Menú al que pertenece la fila, o null si es el primer nivel.</param>
    public sealed record MenuEntryDrop(MenuEntry Source, MenuEntry Target, MenuEntry Menu, DropPosition Position);
}
