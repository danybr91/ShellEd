using System;

namespace ShellEd
{
    /// <summary>Describe una entrada quitada que se puede recuperar.</summary>
    public sealed class RemovedMenuEntry
    {
        public string Id { get; init; }
        public string Name { get; init; }
        public string Path { get; init; }
        public bool IsMachine { get; init; }
        public bool IsDisabled { get; init; }
        public bool KeyCreated { get; init; }
        public DateTime RemovedAt { get; init; }

        /// <summary>Ámbito de una entrada del menú moderno, o null si es del clásico.</summary>
        public string ModernScope { get; init; }
        public bool IsModern { get { return ModernScope != null; } }

        public string Scope { get { return IsModern ? ModernScope + " · Menú moderno" : MenuScopeDescription.Describe(Path); } }
        public string Owner { get { return IsMachine ? "Todo el equipo" : "Este usuario"; } }
    }
}
