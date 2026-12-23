using System;
using System.Collections.Generic;

namespace ShellEd
{
    /// <summary>Gestiona el historial de cambios y sus operaciones de deshacer y rehacer.</summary>
    public sealed class UndoRedoService
    {
        private readonly List<HistoryAction> undoStack = new List<HistoryAction>();
        private readonly List<HistoryAction> redoStack = new List<HistoryAction>();
        private bool canMergeLastAction;

        public event EventHandler StateChanged;

        public bool CanUndo { get { return undoStack.Count > 0; } }
        public bool CanRedo { get { return redoStack.Count > 0; } }
        public bool IsApplying { get; private set; }

        /// <summary>Entrada a la que afecta el próximo cambio que se deshará o rehará.</summary>
        public object UndoOwner => undoStack.Count > 0 ? undoStack[undoStack.Count - 1].Owner : null;
        public object RedoOwner => redoStack.Count > 0 ? redoStack[redoStack.Count - 1].Owner : null;

        /// <param name="owner">Entrada que ha cambiado, para poder elegirla al deshacer y olvidar sus cambios al guardarla.</param>
        /// <param name="isOrder">El cambio es del orden del menú y no de los datos de la entrada.</param>
        public void Record(Action undo, Action redo, string mergeKey = null, object owner = null, bool isOrder = false)
        {
            if (IsApplying || undo == null || redo == null)
            {
                return;
            }

            redoStack.Clear();
            if (canMergeLastAction && mergeKey != null && undoStack.Count > 0
                && String.Equals(undoStack[undoStack.Count - 1].MergeKey, mergeKey, StringComparison.Ordinal))
            {
                undoStack[undoStack.Count - 1].Redo = redo;
            }
            else
            {
                undoStack.Add(new HistoryAction { MergeKey = mergeKey, Undo = undo, Redo = redo, Owner = owner, IsOrder = isOrder });
            }

            canMergeLastAction = mergeKey != null;
            OnStateChanged();
        }

        public bool Undo()
        {
            return Apply(undoStack, redoStack, action => action.Undo());
        }

        public bool Redo()
        {
            return Apply(redoStack, undoStack, action => action.Redo());
        }

        public void BreakMerge()
        {
            canMergeLastAction = false;
        }

        /// <summary>Olvida los cambios que cumplan la condición, según su entrada y si son del orden, y conserva los demás.</summary>
        public void Forget(Func<object, bool, bool> matches)
        {
            undoStack.RemoveAll(action => action.Owner != null && matches(action.Owner, action.IsOrder));
            redoStack.RemoveAll(action => action.Owner != null && matches(action.Owner, action.IsOrder));
            canMergeLastAction = false;
            OnStateChanged();
        }

        public void Clear()
        {
            undoStack.Clear();
            redoStack.Clear();
            canMergeLastAction = false;
            OnStateChanged();
        }

        private bool Apply(List<HistoryAction> source, List<HistoryAction> destination, Action<HistoryAction> apply)
        {
            if (source.Count == 0)
            {
                return false;
            }

            HistoryAction action = source[source.Count - 1];
            source.RemoveAt(source.Count - 1);
            canMergeLastAction = false;
            try
            {
                IsApplying = true;
                apply(action);
                destination.Add(action);
                return true;
            }
            catch
            {
                source.Add(action);
                throw;
            }
            finally
            {
                IsApplying = false;
                OnStateChanged();
            }
        }

        private void OnStateChanged()
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
