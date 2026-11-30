namespace WorkflowRecorder.Commands;

public sealed class UndoRedoManager
{
    private readonly Stack<IUndoableCommand> _undoStack = new();
    private readonly Stack<IUndoableCommand> _redoStack = new();
    private int _savePointVersion;
    private int _currentVersion;
    private int _nextVersion = 1;
    private readonly Stack<int> _undoVersions = new();
    private readonly Stack<int> _redoVersions = new();

    public event EventHandler? StateChanged;

    public bool CanUndo => _undoStack.Count > 0;

    public bool CanRedo => _redoStack.Count > 0;

    public string? NextUndoDescription => _undoStack.TryPeek(out var cmd) ? cmd.Description : null;

    public string? NextRedoDescription => _redoStack.TryPeek(out var cmd) ? cmd.Description : null;

    public bool IsDirty => _currentVersion != _savePointVersion;

    public void Execute(IUndoableCommand command)
    {
        command.Execute();
        _undoStack.Push(command);
        _undoVersions.Push(_currentVersion);
        _currentVersion = _nextVersion++;
        _redoStack.Clear();
        _redoVersions.Clear();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool Undo()
    {
        if (!_undoStack.TryPop(out var command))
            return false;

        command.Undo();
        _redoStack.Push(command);
        _redoVersions.Push(_currentVersion);
        _currentVersion = _undoVersions.Pop();
        StateChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool Redo()
    {
        if (!_redoStack.TryPop(out var command))
            return false;

        command.Execute();
        _undoStack.Push(command);
        _undoVersions.Push(_currentVersion);
        _currentVersion = _redoVersions.Pop();
        StateChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void MarkSaved()
    {
        _savePointVersion = _currentVersion;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        _undoVersions.Clear();
        _redoVersions.Clear();
        _currentVersion = 0;
        _savePointVersion = 0;
        _nextVersion = 1;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
