using System.Collections.Generic;

namespace ShellEd
{
    /// <summary>Cómo ha quedado el menú moderno después de guardarlo.</summary>
    /// <param name="Slots">Hueco de cada entrada, en el orden en que se han guardado.</param>
    internal sealed record ModernSaveResult(IReadOnlyList<int> Slots)
    {
        /// <summary>Copia que se conserva de cada entrada quitada, por su hueco.</summary>
        public Dictionary<int, string> Removed { get; } = new();

        /// <summary>Copia de cada comando quitado de un submenú, en el orden en que se han pedido.</summary>
        public List<string> Copies { get; } = new();

        /// <summary>Motivo por el que no se ha podido quitar una entrada, por su hueco.</summary>
        public Dictionary<int, string> Errors { get; } = new();
    }
}
