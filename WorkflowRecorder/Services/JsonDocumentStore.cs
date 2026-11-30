using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WorkflowRecorder.Models;

namespace WorkflowRecorder.Services;

public static class JsonDocumentStore
{
    public const string FileExtension = ".json";
    public const string FileDialogFilter = "任务图文档 (*.json)|*.json|所有文件 (*.*)|*.*";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static string Serialize(WorkflowDocument document)
    {
        document.UpdatedAt = DateTimeOffset.Now;
        return JsonSerializer.Serialize(document, SerializerOptions);
    }

    public static WorkflowDocument Deserialize(string json)
    {
        var doc = JsonSerializer.Deserialize<WorkflowDocument>(json, SerializerOptions)
            ?? throw new InvalidDataException("无法解析工作流程文档：JSON 内容为空或格式无效。");

        doc.Timelines ??= [];
        foreach (var timeline in doc.Timelines)
        {
            timeline.Root ??= new WorkflowNode { Kind = NodeKind.Main, Text = "主线节点" };
            SanitizeNode(timeline.Root, NodeKind.Main);
        }

        doc.RebuildAllLinks();
        return doc;
    }

    public static void SaveToFile(WorkflowDocument document, string filePath)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(directory) && !Directory.Exists(directory))
            Directory.CreateDirectory(directory);

        var json = Serialize(document);
        File.WriteAllText(filePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public static WorkflowDocument LoadFromFile(string filePath)
    {
        var json = File.ReadAllText(filePath, Encoding.UTF8);
        var doc = Deserialize(json);
        if (string.IsNullOrWhiteSpace(doc.Title))
            doc.Title = DocumentSession.ExtractCleanTitle(filePath);
        return doc;
    }

    private static void SanitizeNode(WorkflowNode node, NodeKind expectedKind)
    {
        node.Kind = expectedKind;
        if (!node.Behavior.CanBeCollapsedSelf)
            node.IsCollapsed = false;
        node.Text ??= string.Empty;
        node.Branches ??= [];
        node.Attachments ??= [];
        node.Attachments.RemoveAll(a => a is null || string.IsNullOrWhiteSpace(a.FilePath));
        foreach (var attachment in node.Attachments)
        {
            if (string.IsNullOrWhiteSpace(attachment.DisplayName))
                attachment.DisplayName = Path.GetFileName(attachment.FilePath);
        }

        if (node.MainNext is not null)
        {
            SanitizeNode(node.MainNext, expectedKind);
        }

        foreach (var branch in node.Branches)
        {
            SanitizeNode(branch, NodeKind.Branch);
        }
    }
}
