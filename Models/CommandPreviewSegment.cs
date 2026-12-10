namespace ShellEd
{
    /// <summary>Identifica una parte coloreable de la línea simulada.</summary>
    internal sealed class CommandPreviewSegment
    {
        public CommandPreviewSegment(string text, CommandPreviewSegmentKind kind)
        {
            Text = text;
            Kind = kind;
        }

        public string Text { get; private set; }

        public CommandPreviewSegmentKind Kind { get; private set; }
    }

    internal enum CommandPreviewSegmentKind
    {
        Executable,
        Parameter,
        ParameterDelimiter,
        QuotedParameter,
        UnquotedWildcard,
        Quote,
        UnclosedQuote
    }
}
