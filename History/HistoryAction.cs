using System;

namespace ShellEd
{
    /// <summary>Representa una acción registrada para deshacer y rehacer.</summary>
    internal sealed class HistoryAction
    {
        public string MergeKey { get; set; }
        public object Owner { get; set; }
        public bool IsOrder { get; set; }
        public Action Undo { get; set; }
        public Action Redo { get; set; }
    }
}
