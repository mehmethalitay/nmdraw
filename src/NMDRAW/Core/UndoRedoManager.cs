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
            foreach (var entity in _entities)
                _document.AddEntityInternal(entity);
        }

        public void Undo()
        {
            foreach (var entity in _entities)
                _document.RemoveEntityInternal(entity);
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
            foreach (var entity in _entities)
            {
                entity.IsSelected = false;
                _document.RemoveEntityInternal(entity);
            }
        }

        public void Undo()
        {
            foreach (var entity in _entities)
                _document.AddEntityInternal(entity);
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
            foreach (var r in _removed)
            {
                r.IsSelected = false;
                _document.RemoveEntityInternal(r);
            }
            foreach (var a in _added)
            {
                _document.AddEntityInternal(a);
            }
        }

        public void Undo()
        {
            foreach (var a in _added)
            {
                a.IsSelected = false;
                _document.RemoveEntityInternal(a);
            }
            foreach (var r in _removed)
            {
                _document.AddEntityInternal(r);
            }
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
