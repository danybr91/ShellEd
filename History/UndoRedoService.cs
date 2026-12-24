using System;
using System.Collections.Generic;
using System.Linq;

namespace ShellEd
{
    /// <summary>
    /// Historial de cambios de un menú. Guardar no lo vacía: solo anota en qué punto está lo guardado, para poder deshacer
    /// también después.
    /// </summary>
    public sealed class UndoRedoService
    {
        private const int Unknown = -1;
        private readonly List<HistoryAction> actions = new List<HistoryAction>();
        private List<HistoryAction> group;
        private bool canMergeLastAction;

        /// <summary>
        /// Si se deshace más allá de lo guardado y se cambia otra cosa, lo guardado deja de estar en el historial. Aquí
        /// quedan los cambios que llevan a él desde <see cref="branchPosition"/>.
        /// </summary>
        private List<HistoryAction> savedBranch;
        private int branchPosition;

        public event EventHandler StateChanged;

        public bool CanUndo => Position > 0;
        public bool CanRedo => Position < actions.Count;
        public bool IsApplying { get; private set; }

        /// <summary>Número de cambios aplicados.</summary>
        public int Position { get; private set; }

        /// <summary>Punto del historial que está guardado, o -1 si no está en él.</summary>
        public int SavedPosition { get; private set; }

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

            // Lo que ya está guardado no se junta con lo que se cambie después.
            HistoryAction last = canMergeLastAction && CanUndo && Position != SavedPosition ? actions[Position - 1] : null;
            if (mergeKey != null && last?.MergeKey == mergeKey)
            {
                last.Text = text;
                last.Redo = redo;
                if (after != null && Equals(last.Before, after)) actions.RemoveAt(--Position);
            }
            else
            {
                KeepSavedBranch();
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

        /// <summary>Vuelve a lo guardado. Devuelve falso si el historial no permite llegar a él.</summary>
        public bool ReturnToSaved()
        {
            if (SavedPosition != Unknown) return Move(SavedPosition);
            if (savedBranch == null) return false;
            Move(branchPosition);
            actions.RemoveRange(Position, actions.Count - Position);
            actions.AddRange(savedBranch);
            SavedPosition = actions.Count;
            savedBranch = null;
            return Move(SavedPosition);
        }

        /// <summary>Volver a lo guardado perdería los cambios de ahora, que no se podrían rehacer.</summary>
        public bool LosesChangesOnReturn => SavedPosition == Unknown;

        /// <param name="isComplete">Falso si algo no se ha podido guardar: lo guardado no es entonces ningún punto del historial.</param>
        public void MarkSaved(bool isComplete = true)
        {
            SavedPosition = isComplete ? Position : Unknown;
            savedBranch = null;
            canMergeLastAction = false;
            OnStateChanged();
        }

        public void Clear()
        {
            actions.Clear();
            Position = 0;
            MarkSaved();
        }

        private void KeepSavedBranch()
        {
            if (SavedPosition > Position)
            {
                savedBranch = actions.GetRange(Position, SavedPosition - Position);
                SavedPosition = Unknown;
            }
            else if (savedBranch != null && branchPosition > Position)
            {
                savedBranch.InsertRange(0, actions.GetRange(Position, branchPosition - Position));
            }
            else
            {
                return;
            }
            branchPosition = Position;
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
