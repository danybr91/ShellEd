using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace ShellEd.Probe
{
    /// <summary>Maneja una ventana de ShellEd sin mostrarla.</summary>
    internal sealed class WindowDriver
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        public MainWindow Window { get; } = new MainWindow();

        public MenuEntry Selected
        {
            get => Window.SelectedEntry;
            set => Window.SelectedEntry = value;
        }

        public ObservableCollection<MenuEntry> Entries => Window.CurrentEntries;

        public MenuEntry Find(string name) => Entries.Single(entry => entry.Name == name);

        public void Open(string name)
        {
            Selected = Find(name);
            Call("OpenSubmenu");
            Show();
        }

        /// <summary>Llena la vista previa, que la ventana no actualiza mientras está oculta.</summary>
        public void Show() => Call("FillPreview", (IEnumerable<MenuEntry>)Call("CreateModeEntries", MenuEditorMode.Extended));

        public string Names() => string.Join(",", Entries.Select(entry => entry.Name));

        /// <summary>Lo que sigue sin guardar, para explicar un fallo.</summary>
        public string Pending() => string.Join(",", Get<IReadOnlyCollection<MenuEntry>>("pendingEntries").Select(entry => entry.Name))
            + $" (total {Window.PendingCount}, orden {Get<bool>("isRootReordered")}, menús {string.Join(",", Get<IReadOnlyCollection<MenuEntry>>("reorderedMenus").Select(entry => entry.Name))})";

        public void ClearHistory() => Get<UndoRedoService>("undoRedoService").Clear();

        public T Get<T>(string field) => (T)typeof(MainWindow).GetField(field, Members).GetValue(Window);

        public void Set(string field, object value) => typeof(MainWindow).GetField(field, Members).SetValue(Window, value);

        public object Call(string method, params object[] arguments)
        {
            try
            {
                return typeof(MainWindow).GetMethod(method, Members).Invoke(Window, arguments);
            }
            catch (TargetInvocationException error)
            {
                ExceptionDispatchInfo.Capture(error.InnerException).Throw();
                throw;
            }
        }
    }
}