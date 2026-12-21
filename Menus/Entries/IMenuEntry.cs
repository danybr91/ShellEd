using System.Windows.Media;

namespace ShellEd
{
    public interface IShellEdCapabilities
    {
        bool CanEdit { get; }
        bool CanShowHide { get; }
        bool CanMove { get; }
        bool CanReorder { get; }
    }

    public interface IMenuEntry : IShellEdCapabilities
    {
        string Name { get; set; }
        ImageSource DisplayIcon { get; set; }
    }
}
