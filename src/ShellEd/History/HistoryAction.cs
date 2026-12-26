using System;

namespace ShellEd
{
    /// <summary>Representa una acción registrada para deshacer y rehacer.</summary>
    internal sealed class HistoryAction
    {
        /// <summary>Lo que ha cambiado, para mostrarlo en el historial.</summary>
        public string Text { get; set; }
        public string MergeKey { get; set; }

        /// <summary>Valor anterior al primero de los cambios seguidos que reúne.</summary>
        public object Before { get; set; }
        public object Owner { get; set; }
        public Action Undo { get; set; }
        public Action Redo { get; set; }
    }
}
