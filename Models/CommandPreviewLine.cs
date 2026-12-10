using System;
using System.Collections.Generic;

namespace ShellEd
{
    /// <summary>Una línea simulada y sus tramos para colorear.</summary>
    internal sealed class CommandPreviewLine
    {
        public CommandPreviewLine(string text)
        {
            Text = text;
            Segments = GetSegments(text);
            foreach (CommandPreviewSegment segment in Segments)
            {
                if (segment.Kind == CommandPreviewSegmentKind.UnclosedQuote)
                {
                    HasUnclosedQuote = true;
                    break;
                }
            }
        }

        public string Text { get; private set; }

        public IList<CommandPreviewSegment> Segments { get; private set; }

        public bool HasUnclosedQuote { get; private set; }

        private static IList<CommandPreviewSegment> GetSegments(string text)
        {
            List<CommandPreviewSegment> segments = new List<CommandPreviewSegment>();
            int position = 0;
            int closingQuote = text.StartsWith("\"", System.StringComparison.Ordinal)
                ? FindUnescapedQuote(text, 1)
                : -1;
            if (text.StartsWith("\"", System.StringComparison.Ordinal) && closingQuote < 0)
            {
                AddSegment(segments, "\"", CommandPreviewSegmentKind.UnclosedQuote);
                AddSegment(segments, text.Substring(1), CommandPreviewSegmentKind.Executable);
                return segments;
            }

            if (closingQuote > 0
                && (closingQuote == text.Length - 1 || char.IsWhiteSpace(text[closingQuote + 1])))
            {
                AddSegment(segments, "\"", CommandPreviewSegmentKind.Quote);
                AddSegment(segments, text.Substring(1, closingQuote - 1), CommandPreviewSegmentKind.Executable);
                AddSegment(segments, "\"", CommandPreviewSegmentKind.Quote);
                position = closingQuote + 1;
            }
            else
            {
                position = GetUnquotedExecutableEnd(text);
                AddSegment(segments, text.Substring(0, position), CommandPreviewSegmentKind.Executable);
            }

            AddParameterSegments(text.Substring(position), segments);
            return segments;
        }

        private static int GetUnquotedExecutableEnd(string text)
        {
            for (int index = 0; index < text.Length; index++)
            {
                if (char.IsWhiteSpace(text[index]))
                {
                    return index;
                }
            }

            return text.Length;
        }

        private static void AddParameterSegments(string parameters, IList<CommandPreviewSegment> segments)
        {
            int position = 0;
            while (position < parameters.Length)
            {
                int openingQuote = FindUnescapedQuote(parameters, position);
                if (openingQuote < 0)
                {
                    AddUnquotedParameterSegments(parameters.Substring(position), segments);
                    return;
                }

                AddUnquotedParameterSegments(parameters.Substring(position, openingQuote - position), segments);
                int closingQuote = FindUnescapedQuote(parameters, openingQuote + 1);
                if (closingQuote < 0)
                {
                    AddSegment(segments, "\"", CommandPreviewSegmentKind.UnclosedQuote);
                    AddSegment(segments, parameters.Substring(openingQuote + 1),
                        CommandPreviewSegmentKind.QuotedParameter);
                    return;
                }

                AddSegment(segments, "\"", CommandPreviewSegmentKind.Quote);
                AddSegment(segments, parameters.Substring(openingQuote + 1, closingQuote - openingQuote - 1),
                    CommandPreviewSegmentKind.QuotedParameter);
                AddSegment(segments, "\"", CommandPreviewSegmentKind.Quote);
                position = closingQuote + 1;
            }
        }

        private static void AddUnquotedParameterSegments(string parameters,
            IList<CommandPreviewSegment> segments)
        {
            int position = 0;
            while (position < parameters.Length)
            {
                if (Char.IsWhiteSpace(parameters[position]))
                {
                    int delimiterEnd = position + 1;
                    while (delimiterEnd < parameters.Length && Char.IsWhiteSpace(parameters[delimiterEnd]))
                    {
                        delimiterEnd++;
                    }

                    AddSegment(segments, parameters.Substring(position, delimiterEnd - position),
                        CommandPreviewSegmentKind.ParameterDelimiter);
                    position = delimiterEnd;
                    continue;
                }

                int wildcard = FindNextWildcard(parameters, position);
                int delimiter = FindNextWhitespace(parameters, position);
                if (wildcard < 0 && delimiter < 0)
                {
                    AddSegment(segments, parameters.Substring(position), CommandPreviewSegmentKind.Parameter);
                    return;
                }

                if (wildcard >= 0 && (delimiter < 0 || wildcard < delimiter))
                {
                    AddSegment(segments, parameters.Substring(position, wildcard - position),
                        CommandPreviewSegmentKind.Parameter);
                    AddSegment(segments, parameters.Substring(wildcard, 2),
                        CommandPreviewSegmentKind.UnquotedWildcard);
                    position = wildcard + 2;
                }
                else
                {
                    AddSegment(segments, parameters.Substring(position, delimiter - position),
                        CommandPreviewSegmentKind.Parameter);
                    position = delimiter;
                }
            }
        }

        private static int FindNextWhitespace(string text, int startIndex)
        {
            for (int index = startIndex; index < text.Length; index++)
            {
                if (Char.IsWhiteSpace(text[index]))
                {
                    return index;
                }
            }

            return -1;
        }

        private static int FindNextWildcard(string parameters, int startIndex)
        {
            int fileNumber = parameters.IndexOf("%1", startIndex, System.StringComparison.OrdinalIgnoreCase);
            int selectedItem = parameters.IndexOf("%v", startIndex, System.StringComparison.OrdinalIgnoreCase);
            if (fileNumber < 0)
            {
                return selectedItem;
            }

            if (selectedItem < 0)
            {
                return fileNumber;
            }

            return System.Math.Min(fileNumber, selectedItem);
        }

        private static int FindUnescapedQuote(string text, int startIndex)
        {
            for (int index = startIndex; index < text.Length; index++)
            {
                if (text[index] != '"')
                {
                    continue;
                }

                int backslashCount = 0;
                for (int previous = index - 1; previous >= 0 && text[previous] == '\\'; previous--)
                {
                    backslashCount++;
                }

                if (backslashCount % 2 == 0)
                {
                    return index;
                }
            }

            return -1;
        }

        private static void AddSegment(IList<CommandPreviewSegment> segments, string text,
            CommandPreviewSegmentKind kind)
        {
            if (text.Length > 0)
            {
                segments.Add(new CommandPreviewSegment(text, kind));
            }
        }
    }
}
