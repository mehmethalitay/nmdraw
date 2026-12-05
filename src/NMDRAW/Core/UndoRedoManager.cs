using System;
using System.Collections.Generic;
using NMDRAW.Core.Entities;

namespace NMDRAW.Core
{
    public interface IUndoableAction
    {
        string Description { get; }
        void Execute();
        void Undo();
    }

    public sealed class DelegateUndoAction : IUndoableAction
    {
        private readonly Action _execute;
        private readonly Action _undo;

        public string Description { get; }

        public DelegateUndoAction(string description, Action execute, Action undo)
        {
            Description = description ?? "İşlem";
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _undo = undo ?? throw new ArgumentNullException(nameof(undo));
        }

        public void Execute() => _execute();
        public void Undo() => _undo();
    }

    public sealed class AddEntitiesAction : IUndoableAction
    {
        private readonly CadDocument _document;
        private readonly List<CadEntity> _entities;

        public string Description { get; }

        public AddEntitiesAction(CadDocument document, IEnumerable<CadEntity> entities, string description = "Çizim")
        {
            _document = document;
            _entities = new List<CadEntity>(entities);
            Description = description;
        }

        public AddEntitiesAction(CadDocument document, CadEntity entity, string description = "Çizim")
            : this(document, new[] { entity }, description)
        {
        }

        public void Execute()
        {
            _document.AddEntitiesBulkInternal(_entities);
        }

        public void Undo()
        {
            _document.RemoveEntitiesBulkInternal(_entities);
        }
    }

    public sealed class RemoveEntitiesAction : IUndoableAction
    {
        private readonly CadDocument _document;
        private readonly List<CadEntity> _entities;

        public string Description { get; }

        public RemoveEntitiesAction(CadDocument document, IEnumerable<CadEntity> entities, string description = "Sil")
        {
            _document = document;
            _entities = new List<CadEntity>(entities);
            Description = description;
        }

        public void Execute()
        {
            for (int i = 0; i < _entities.Count; i++)
                _entities[i].IsSelected = false;

            _document.RemoveEntitiesBulkInternal(_entities);
        }

        public void Undo()
        {
            _document.AddEntitiesBulkInternal(_entities);
        }
    }

    public sealed class BatchEditAction : IUndoableAction
    {
        private readonly CadDocument _document;
        private readonly List<CadEntity> _removed;
        private readonly List<CadEntity> _added;

        public string Description { get; }

        public BatchEditAction(
            CadDocument document,
            IEnumerable<CadEntity> removed,
            IEnumerable<CadEntity> added,
            string description)
        {
            _document = document ?? throw new ArgumentNullException(nameof(document));
            _removed = removed != null ? new List<CadEntity>(removed) : new List<CadEntity>();
            _added = added != null ? new List<CadEntity>(added) : new List<CadEntity>();
            Description = description ?? "Düzenle";
        }

        public void Execute()
        {
            for (int i = 0; i < _removed.Count; i++)
                _removed[i].IsSelected = false;

            _document.RemoveEntitiesBulkInternal(_removed);
            _document.AddEntitiesBulkInternal(_added);
        }

        public void Undo()
        {
            for (int i = 0; i < _added.Count; i++)
                _added[i].IsSelected = false;

            _document.RemoveEntitiesBulkInternal(_added);
            _document.AddEntitiesBulkInternal(_removed);
        }
    }

    public class UndoRedoManager
    {
        private readonly Stack<IUndoableAction> _undoStack = new Stack<IUndoableAction>();
        private readonly Stack<IUndoableAction> _redoStack = new Stack<IUndoableAction>();

        public event EventHandler StateChanged;

        public bool CanUndo => _undoStack.Count > 0;
        public bool CanRedo => _redoStack.Count > 0;

        public void ExecuteAction(IUndoableAction action)
        {
            if (action == null) return;
            action.Execute();
            _undoStack.Push(action);
            _redoStack.Clear();
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        public string Undo()
        {
            if (_undoStack.Count == 0) return null;
            var action = _undoStack.Pop();
            action.Undo();
            _redoStack.Push(action);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return action.Description;
        }

        public string Redo()
        {
            if (_redoStack.Count == 0) return null;
            var action = _redoStack.Pop();
            action.Execute();
            _undoStack.Push(action);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return action.Description;
        }

        public void Clear()
        {
            _undoStack.Clear();
            _redoStack.Clear();
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
