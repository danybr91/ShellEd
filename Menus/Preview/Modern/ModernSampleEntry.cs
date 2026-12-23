using System.Collections.Generic;

namespace ShellEd
{
    /// <summary>Parte del menú moderno que pone Windows. Solo se muestra: no se puede elegir ni editar.</summary>
    public sealed class ModernSampleEntry : MenuEntry
    {
        internal ModernSampleEntry(string name, string glyph = null, bool isMenu = false)
        {
            Name = name;
            Glyph = glyph;
            Kind = isMenu ? MenuEntryKind.Menu : MenuEntryKind.Command;
        }

        /// <summary>Símbolo de Windows que hace de icono.</summary>
        public string Glyph { get; }

        /// <summary>Botones de la fila de iconos, o null si es una fila normal.</summary>
        public IReadOnlyList<ModernSampleEntry> Buttons { get; init; }

        /// <summary>Título de un grupo de entradas, que van debajo o, si es un menú, en su submenú.</summary>
        public bool IsHeading { get; init; }

        public override bool IsSelectable => false;
        public override bool IsInteractive => IsHeading && IsMenu;
        public override bool CanEdit => false;
        public override bool CanShowHide => false;
        public override bool CanMove => false;
        public override bool CanReorder => false;
    }
}
