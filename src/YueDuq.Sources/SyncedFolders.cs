namespace YueDuq.Sources;

/// <summary>探测到的云同步目录。</summary>
public sealed record DetectedSyncedFolder(string Name, string Path);

/// <summary>云盘同步目录探测：iCloud（Windows 版 iCloud 同步目录）与 OneDrive（环境变量）。</summary>
public static class SyncedFolders
{
    /// <summary>探测本机存在的云同步目录（用于源管理页预填）。</summary>
    public static IReadOnlyList<DetectedSyncedFolder> Detect()
    {
        var result = new List<DetectedSyncedFolder>();

        // iCloud：Windows 版 iCloud 默认把“iCloud 云盘”同步到用户目录下 iCloudDrive
        var icloudPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "iCloudDrive");
        if (Directory.Exists(icloudPath))
        {
            result.Add(new DetectedSyncedFolder("iCloud 云盘", icloudPath));
        }

        // OneDrive：通过环境变量探测（个人版 / 工作或学校版）
        AddOneDrive(result, "OneDrive", "OneDrive");
        AddOneDrive(result, "OneDriveConsumer", "OneDrive");
        AddOneDrive(result, "OneDriveCommercial", "OneDrive 工作/学校");

        return result;
    }

    private static void AddOneDrive(List<DetectedSyncedFolder> result, string variableName, string displayName)
    {
        var dir = Environment.GetEnvironmentVariable(variableName);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            return;
        }

        if (result.Any(r => string.Equals(r.Path, dir, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        result.Add(new DetectedSyncedFolder(displayName, dir));
    }
}
