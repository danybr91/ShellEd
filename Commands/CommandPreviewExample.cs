using System.Collections.Generic;

namespace ShellEd
{
    /// <summary>Un caso de sustitución que se muestra en la vista previa.</summary>
    internal sealed class CommandPreviewExample
    {
        public CommandPreviewExample(string title)
        {
            Title = title;
            Lines = new List<CommandPreviewLine>();
        }

        public string Title { get; private set; }

        public IList<CommandPreviewLine> Lines { get; private set; }
    }
}
