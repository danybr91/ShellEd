using System;
using System.Collections.Generic;
using System.Linq;

namespace ShellEd
{
    /// <summary>Historial de cambios sin guardar de un menú.</summary>
    public sealed class UndoRedoService
    {
        private readonly List<HistoryAction> actions = new List<HistoryAction>();
        private List<HistoryAction> group;
        private bool canMergeLastAction;

        public event EventHandler StateChanged;

        public bool CanUndo => Position > 0;
        public bool CanRedo => Position < actions.Count;
        public bool IsApplying { get; private set; }

        /// <summary>Número de cambios aplicados.</summary>
        public int Position { get; private set; }

        /// <summary>Descripción de todos los cambios, del primero al último, también los deshechos.</summary>
        public IReadOnlyList<string> Texts => actions.Select(action => action.Text).ToList();

        /// <summary>Entrada a la que afecta el próximo cambio que se deshará o rehará.</summary>
        public object UndoOwner => CanUndo ? actions[Position - 1].Owner : null;
        public object RedoOwner => CanRedo ? actions[Position].Owner : null;

        /// <param name="owner">Entrada que ha cambiado, para poder elegirla al deshacer.</param>
        /// <param name="mergeKey">Los cambios seguidos con la misma clave cuentan como uno.</param>
        /// <param name="before">Valor anterior, para descartar el cambio si se vuelve a él.</param>
        public void Record(string text, Action undo, Action redo, object owner = null, string mergeKey = null, object before = null, object after = null)
        {
            if (IsApplying) return;
            var action = new HistoryAction { Text = text, MergeKey = mergeKey, Before = before, Undo = undo, Redo = redo, Owner = owner };
            if (group != null)
            {
                group.Add(action);
                return;
            }

            HistoryAction last = canMergeLastAction && CanUndo ? actions[Position - 1] : null;
            if (mergeKey != null && last?.MergeKey == mergeKey)
            {
                last.Text = text;
                last.Redo = redo;
                if (after != null && Equals(last.Before, after)) actions.RemoveAt(--Position);
            }
            else
            {
                actions.RemoveRange(Position, actions.Count - Position);
                actions.Add(action);
                Position++;
            }
            canMergeLastAction = true;
            OnStateChanged();
        }

        /// <summary>Junta en un solo paso todos los cambios que haga la acción. Si falla, los deshace.</summary>
        public void Group(string text, object owner, Action changes)
        {
            var steps = group = new List<HistoryAction>();
            void Undo()
            {
                foreach (HistoryAction step in Enumerable.Reverse(steps)) step.Undo();
            }

            try
            {
                changes();
            }
            catch
            {
                group = null;
                Run(Undo);
                throw;
            }
            finally
            {
                group = null;
            }
            if (steps.Count > 0) Record(text, Undo, () => steps.ForEach(step => step.Redo()), owner);
        }

        public bool Undo() => CanUndo && Move(Position - 1);

        public bool Redo() => CanRedo && Move(Position + 1);

        /// <summary>Deshace o rehace hasta un punto del historial.</summary>
        public bool Move(int position)
        {
            if (position < 0 || position > actions.Count) return false;
            canMergeLastAction = false;
            try
            {
                while (Position > position)
                {
                    Run(actions[Position - 1].Undo);
                    Position--;
                }
                while (Position < position)
                {
                    Run(actions[Position].Redo);
                    Position++;
                }
            }
            finally
            {
                OnStateChanged();
            }
            return true;
        }

        public void Clear()
        {
            actions.Clear();
            Position = 0;
            canMergeLastAction = false;
            OnStateChanged();
        }

        private void Run(Action action)
        {
            IsApplying = true;
            try
            {
                action();
            }
            finally
            {
                IsApplying = false;
            }
        }

        private void OnStateChanged()
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
