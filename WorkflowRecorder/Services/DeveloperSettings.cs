using System.IO;
using System.Text.Json;

namespace WorkflowRecorder.Services;

internal sealed class DeveloperSettings
{
    public const double DefaultExpansionSeconds = 0.5;
    public const double MinExpansionSeconds = 0.025;
    public const double MaxExpansionSeconds = 2.5;
    public const double ExpansionStepSeconds = 0.025;
    public double RadialExpansionSeconds { get; init; } = DefaultExpansionSeconds;

    private static readonly string SettingsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WorkflowRecorder");
    private static readonly string SettingsPath = Path.Combine(SettingsDirectory, "developer-settings.json");

    public static DeveloperSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return Parse(File.ReadAllText(SettingsPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // 配置不可读时使用默认展开时长。
        }
        return new DeveloperSettings();
    }

    internal static DeveloperSettings Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return new DeveloperSettings();

        if (root.TryGetProperty(nameof(RadialExpansionSeconds), out var duration))
        {
            if (duration.ValueKind == JsonValueKind.Number && duration.TryGetDouble(out double seconds) &&
                seconds is >= MinExpansionSeconds and <= MaxExpansionSeconds)
                return new DeveloperSettings { RadialExpansionSeconds = Math.Round(seconds, 3) };
        }
        else if (root.TryGetProperty("RadialAnimationSpeedPercent", out var speed) &&
                 speed.ValueKind == JsonValueKind.Number && speed.TryGetInt32(out int percent) && percent is >= 10 and <= 1000)
        {
            // 旧版五按钮主环在 1× 下共用 249 ms，按最接近的滑块刻度迁移。
            double seconds = 0.249 * 100 / percent;
            double snapped = Math.Round(seconds / ExpansionStepSeconds) * ExpansionStepSeconds;
            return new DeveloperSettings { RadialExpansionSeconds = Math.Round(snapped, 3) };
        }
        return new DeveloperSettings();
    }

    public bool TrySave()
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            string temporaryPath = Path.Combine(SettingsDirectory, Path.GetRandomFileName());
            try
            {
                File.WriteAllText(temporaryPath, JsonSerializer.Serialize(this));
                File.Move(temporaryPath, SettingsPath, overwrite: true);
            }
            finally
            {
                File.Delete(temporaryPath);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
