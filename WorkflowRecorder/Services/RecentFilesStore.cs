using System.IO;
using System.Text;
using System.Text.Json;

namespace WorkflowRecorder.Services;

public static class RecentFilesStore
{
    private const int MaxEntries = 15;

    private static string StoreFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WorkflowRecorder",
        "recent.json");

    public static List<string> Load()
    {
        try
        {
            if (!File.Exists(StoreFilePath))
                return [];

            var json = File.ReadAllText(StoreFilePath, Encoding.UTF8);
            var list = JsonSerializer.Deserialize<List<string>>(json) ?? [];
            return list
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxEntries)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    public static void Record(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return;

        var list = Load();
        list.RemoveAll(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, filePath);
        if (list.Count > MaxEntries)
            list.RemoveRange(MaxEntries, list.Count - MaxEntries);

        Save(list);
    }

    public static void ReplacePath(string oldPath, string newPath)
    {
        if (string.IsNullOrWhiteSpace(oldPath) || string.IsNullOrWhiteSpace(newPath))
            return;

        var list = Load();
        int idx = list.FindIndex(p => string.Equals(p, oldPath, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            list[idx] = newPath;
            Save(list);
        }
        else
        {
            Record(newPath);
        }
    }

    private static void Save(List<string> list)
    {
        try
        {
            var dir = Path.GetDirectoryName(StoreFilePath);
            if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(StoreFilePath, json, new UTF8Encoding(false));
        }
        catch
        {
        }
    }
}
