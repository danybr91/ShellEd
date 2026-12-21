using System.ComponentModel;

namespace ShellEd
{
    public sealed class CommandVisibility : INotifyPropertyChanged
    {
        public CommandVisibility(string path, bool hidden, bool extended, bool canChangeExtended, string? position, bool isWindowsVerb = false)
        {
            Path = path;
            IsWindowsVerb = isWindowsVerb;
            OriginalHidden = IsHidden = hidden;
            OriginalExtended = IsExtended = extended;
            CanChangeExtended = canChangeExtended;
            OriginalPosition = Position = position;
        }

        public string Path { get; }
        public bool IsWindowsVerb { get; }
        public bool OriginalHidden { get; internal set; }
        public bool OriginalExtended { get; internal set; }
        public string? OriginalPosition { get; internal set; }
        public bool IsHidden { get; private set; }
        public bool IsExtended { get; private set; }
        public bool CanChangeExtended { get; }
        public string? Position { get; private set; }
        public bool AtTop => string.Equals(Position, "Top", System.StringComparison.OrdinalIgnoreCase);
        public bool AtBottom => string.Equals(Position, "Bottom", System.StringComparison.OrdinalIgnoreCase);
        public bool Automatic => !AtTop && !AtBottom;
        public bool Changed => IsHidden != OriginalHidden || IsExtended != OriginalExtended || Position != OriginalPosition;
        public event PropertyChangedEventHandler? PropertyChanged;

        public void SetHidden(bool hidden)
        {
            IsHidden = hidden;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsHidden)));
        }

        public void SetExtended(bool extended)
        {
            IsExtended = extended;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExtended)));
        }

        public void SetPosition(string? position)
        {
            Position = position;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }
    }
}
