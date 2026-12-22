using System;
using System.Collections.Generic;

namespace ShellEd
{
    /// <summary>Extensión del menú que se puede mostrar u ocultar para este usuario.</summary>
    public sealed partial class ExtensionMenuEntry : MenuEntry
    {
        internal ExtensionMenuEntry(string classId, string name, string source, string scope, bool hidden)
        {
            ClassId = classId;
            Name = name;
            Source = source;
            Scope = scope;
            Hidden = Hide = hidden;
        }

        public string ClassId { get; }
        public string Source { get; }
        public string Scope { get; private set; }
        public bool Hidden { get; private set; }
        public bool Hide { get; set; }
        public bool Show
        {
            get => !Hide;
            set => Hide = !value;
        }

        /// <summary>Claves de registro de la extensión, o su CLSID si solo se puede bloquear completa.</summary>
        internal List<string> Targets { get; } = new();

        internal bool IsWindows { get; init; }

        public override bool CanEdit => false;
        public override bool CanShowHide => true;
        public override bool CanMove => false;
        public override bool CanReorder => false;

        internal void AddTarget(string target, string scope, bool hidden)
        {
            Targets.Add(target);
            if (!Scope.Contains(scope, StringComparison.OrdinalIgnoreCase)) Scope += ", " + scope;
            Hidden = Hide = Hidden && hidden;
        }
    }
}
