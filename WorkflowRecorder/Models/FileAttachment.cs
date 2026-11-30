namespace WorkflowRecorder.Models;

public sealed class FileAttachment
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string DisplayName { get; set; } = string.Empty;

    public string FilePath { get; set; } = string.Empty;
}
