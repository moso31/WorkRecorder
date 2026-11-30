using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using WorkflowRecorder.Commands;

namespace WorkflowRecorder.Models;

public sealed class DocumentSession : INotifyPropertyChanged
{
    private string? _filePath;
    private Guid? _selectedNodeId;

    public DocumentSession(WorkflowDocument document, string? filePath = null)
    {
        Document = document;
        Document.RebuildAllLinks();
        _filePath = filePath;
        UndoRedo = new UndoRedoManager();
        UndoRedo.StateChanged += (_, _) =>
        {
            Document.UpdatedAt = DateTimeOffset.Now;
            OnPropertyChanged(nameof(IsDirty));
            OnPropertyChanged(nameof(DisplayTitle));
            SessionChanged?.Invoke(this, EventArgs.Empty);
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? SessionChanged;

    public WorkflowDocument Document { get; }

    public UndoRedoManager UndoRedo { get; }

    public string? FilePath
    {
        get => _filePath;
        set
        {
            if (_filePath == value)
                return;
            _filePath = value;
            if (!string.IsNullOrWhiteSpace(value))
                Document.Title = ExtractCleanTitle(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayTitle));
        }
    }

    public Guid? SelectedNodeId
    {
        get => _selectedNodeId;
        set
        {
            if (_selectedNodeId == value)
                return;
            _selectedNodeId = value;
            OnPropertyChanged();
        }
    }

    public bool IsInitialEmptyPlaceholder { get; set; }

    public bool IsUntouchedPlaceholder =>
        IsInitialEmptyPlaceholder && !IsDirty && !UndoRedo.CanUndo && string.IsNullOrWhiteSpace(FilePath);

    public bool IsDirty => UndoRedo.IsDirty;

    public string DisplayTitle => IsDirty ? $"{Document.Title} *" : Document.Title;

    public WorkflowNode? SelectedNode => SelectedNodeId is Guid id ? Document.FindNode(id) : null;

    public void UpdateFilePathOnly(string? filePath)
    {
        if (_filePath == filePath)
            return;
        _filePath = filePath;
        OnPropertyChanged(nameof(FilePath));
        OnPropertyChanged(nameof(DisplayTitle));
    }

    public void NotifySaved(string filePath)
    {
        FilePath = filePath;
        IsInitialEmptyPlaceholder = false;
        UndoRedo.MarkSaved();
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(DisplayTitle));
    }

    public void NotifyTitleChanged()
    {
        OnPropertyChanged(nameof(DisplayTitle));
    }

    public static string ExtractCleanTitle(string filePath)
    {
        var name = Path.GetFileNameWithoutExtension(filePath);
        if (name.EndsWith(".wfdoc", StringComparison.OrdinalIgnoreCase))
            name = name[..^".wfdoc".Length];
        return string.IsNullOrWhiteSpace(name) ? "任务图" : name;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
