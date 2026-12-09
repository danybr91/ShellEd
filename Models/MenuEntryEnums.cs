namespace ShellEd
{
    /// <summary>Indica si una entrada ejecuta un comando o abre un submenú.</summary>
    public enum MenuEntryKind
    {
        Command,
        Menu
    }

    /// <summary>Identifica el ámbito del menú contextual que se edita.</summary>
    public enum MenuEditorMode
    {
        File,
        Folder,
        Background,
        Extended
    }

    /// <summary>Indica el origen de una ubicación de Registro.</summary>
    public enum MenuEntryRegistrySource
    {
        New,
        CurrentUser,
        LocalMachine,
        Merged,
        LegacyShellEd
    }
}
