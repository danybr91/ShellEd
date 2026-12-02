using System;
using System.Collections.Generic;

namespace ShellEd
{
    public sealed class UndoRedoService
    {
        private sealed class HistoryAction
        {
            public string MergeKey { get; set; }
            public Action Undo { get; set; }
            public Action Redo { get; set; }
        }

        private const int MaxHistorySize = 100;
        private readonly List<HistoryAction> undoStack = new List<HistoryAction>();
        private readonly List<HistoryAction> redoStack = new List<HistoryAction>();
        private bool canMergeLastAction;

        public event EventHandler StateChanged;

        public bool CanUndo { get { return undoStack.Count > 0; } }
        public bool CanRedo { get { return redoStack.Count > 0; } }
        public bool IsApplying { get; private set; }

        public void Record(Action undo, Action redo, string mergeKey = null)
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
                undoStack.Add(new HistoryAction { MergeKey = mergeKey, Undo = undo, Redo = redo });
                if (undoStack.Count > MaxHistorySize)
                {
                    undoStack.RemoveAt(0);
                }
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
