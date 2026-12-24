using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;

namespace ShellEd.Probe
{
    /// <summary>Maneja una ventana de ShellEd sin mostrarla.</summary>
    internal sealed class WindowDriver
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        public MainWindow Window { get; } = new MainWindow();

        /// <summary>Respuesta a «Guardar», «Deshacer cambios» o «Cancelar». Sin ella, preguntar es un fallo.</summary>
        public MessageBoxResult? Answer { get; set; }

        /// <summary>Respuesta a si se sustituye lo que ha cambiado fuera de ShellEd.</summary>
        public bool Overwrites { get; set; }

        public string Question { get; private set; }
        public string Error { get; private set; }

        /// <summary>Lo que Windows tenía cada vez que se avisó al Explorador.</summary>
        public List<string> Notices { get; } = new List<string>();
        public Func<string> DescribeWindows { get; set; } = () => null;

        public WindowDriver()
        {
            Set("showSaveErrors", (Action<string>)(text => Error = text));
            Set("askPendingChanges", (Func<string, MessageBoxResult>)(text =>
            {
                Question = text;
                return Answer ?? throw new InvalidOperationException("Pregunta inesperada: " + text);
            }));
            Set("notifyExplorer", (Action)(() => Notices.Add(DescribeWindows())));
            Set("confirmOverwrite", (Func<string, bool>)(text =>
            {
                Question = text;
                return Overwrites;
            }));
        }

        public UndoRedoService History => Get<UndoRedoService>("undoRedoService");

        public void Remove(string name)
        {
            Selected = Find(name);
            Call("Remove_Click", null, null);
            Show();
        }

        public void Rename(string name, string value)
        {
            Selected = Find(name);
            Selected.Name = value;
        }

        public void AddCommand(string name, string program = "notepad.exe")
        {
            Call("AddCommand_Click", null, null);
            Selected.Name = name;
            Selected.Executable = program;
            Show();
        }

        public bool Save()
        {
            Question = Error = null;
            bool saved = (bool)Call("SaveChanges");
            Show();
            return saved;
        }

        public void Undo(int count = 1)
        {
            for (int index = 0; index < count; index++) Call("UndoLastChange");
            Show();
        }

        public void Redo(int count = 1)
        {
            for (int index = 0; index < count; index++) Call("RedoLastChange");
            Show();
        }

        public void Close()
        {
            Call("CloseSubmenu");
            Show();
        }

        /// <summary>Vuelve a leer el menú moderno, que puede ser otro que el de este equipo.</summary>
        public void ReloadModern()
        {
            Call("LoadModernEntries");
            Call("SetMode", Get<MenuEditorMode>("currentMode"));
            Call("UpdatePendingChanges");
        }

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
            + " quitadas " + string.Join(",", Get<IReadOnlyDictionary<MenuEntry, MenuEntry>>("removedEntries").Keys.Select(entry => entry.Name)) + $" ({Error}; total {Window.PendingCount}, orden {Get<bool>("isRootReordered")}, menús {string.Join(",", Get<IReadOnlyCollection<MenuEntry>>("reorderedMenus").Select(entry => entry.Name))})";

        public void ClearHistory() => Call("ClearHistories");

        public T Get<T>(string field) => (T)typeof(MainWindow).GetField(field, Members).GetValue(Window);

        public void Set(string field, object value) => typeof(MainWindow).GetField(field, Members).SetValue(Window, value);

        public object Call(string method, params object[] arguments)
        {
            try
            {
                MethodInfo target = typeof(MainWindow).GetMethod(method, Members);
                // Los parámetros opcionales que faltan llevan su valor por defecto.
                return target.Invoke(Window, arguments.Concat(target.GetParameters().Skip(arguments.Length).Select(parameter => parameter.DefaultValue)).ToArray());
            }
            catch (TargetInvocationException error)
            {
                ExceptionDispatchInfo.Capture(error.InnerException).Throw();
                throw;
            }
        }
    }
}