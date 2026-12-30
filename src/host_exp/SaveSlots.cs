namespace MetalMax2R;

/// <summary>原版电池存档 .sav 与双 CPU 即时快照 .mm2rstate 使用独立文件。</summary>
internal static class SaveSlots
{
    public const int Count = 8;
    public const string DefaultGameId = "mm2r";

    public static string DirectoryOf(string dataFolder) => Path.Combine(dataFolder, "saves", "slots");

    public static string PathOf(string dataFolder, int slot) =>
        Path.Combine(DirectoryOf(dataFolder), $"slot{Math.Clamp(slot, 1, Count)}.sav");

    /// <summary>内存级即时存档文件路径。</summary>
    public static string StatePathOf(string dataFolder, int slot) =>
        Path.Combine(DirectoryOf(dataFolder), $"slot{Math.Clamp(slot, 1, Count)}.mm2rstate");

    public static bool HasState(string dataFolder, int slot) => File.Exists(StatePathOf(dataFolder, slot));

    /// <summary>槽位缩略图的文件名前缀（每个槽位可能留有多张历史截图，读取时取最新一张）。</summary>
    public static string ScreenshotPathOf(string dataFolder, int slot, long timestamp) =>
        Path.Combine(DirectoryOf(dataFolder), $"slot{Math.Clamp(slot, 1, Count)}_{timestamp}.png");

    /// <summary>查找槽位对应的最新缩略图；没有则返回 null。</summary>
    public static string? FindScreenshotPath(string dataFolder, int slot)
    {
        string dir = DirectoryOf(dataFolder);
        if (!Directory.Exists(dir))
        {
            return null;
        }

        return Directory.EnumerateFiles(dir, $"slot{Math.Clamp(slot, 1, Count)}_*.png")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    /// <summary>删除槽位的全部历史缩略图；用于保存/删除时避免旧图残留。</summary>
    public static void DeleteScreenshots(string dataFolder, int slot)
    {
        string dir = DirectoryOf(dataFolder);
        if (!Directory.Exists(dir))
        {
            return;
        }

        foreach (string path in Directory.EnumerateFiles(dir, $"slot{Math.Clamp(slot, 1, Count)}_*.png"))
        {
            try
            {
                File.Delete(path);
            }
            catch
            {
                // 缩略图不是核心数据，失败不影响存档本体。
            }
        }
    }

    /// <summary>删除一个槽位的即时存档本体、备份和缩略图。</summary>
    public static bool DeleteState(string dataFolder, int slot, out string message)
    {
        try
        {
            string statePath = StatePathOf(dataFolder, slot);
            bool existed = File.Exists(statePath);
            if (File.Exists(statePath))
            {
                File.Delete(statePath);
            }
            string backupPath = statePath + ".bak";
            if (File.Exists(backupPath))
            {
                File.Delete(backupPath);
            }
            DeleteScreenshots(dataFolder, slot);
            if (!existed)
            {
                message = $"槽位 {slot} 没有即时存档可删除。";
                return false;
            }
            message = $"已删除槽位 {slot} 的即时存档。";
            return true;
        }
        catch (Exception e)
        {
            message = $"删除即时存档失败: {e.Message}";
            return false;
        }
    }

    /// <summary>捕获一份内存级即时存档到指定路径(必须在非 CPU 线程调用,例如宿主主线程)。</summary>
    public static bool SaveStateToPath(string path, out string message)
    {
        try
        {
            if (!LibRecomp.Savestate.Capture(out byte[] snapshot, out string captureMessage))
            {
                message = "即时存档捕获失败: " + captureMessage;
                return false;
            }

            LibRecomp.BackedUpFile.Write(path, snapshot);
            message = $"已保存即时存档({snapshot.Length / 1024} KB)。";
            return true;
        }
        catch (Exception e)
        {
            message = "即时存档保存失败: " + e.Message;
            return false;
        }
    }

    /// <summary>捕获一份内存级即时存档到槽位(必须在非 CPU 线程调用,例如宿主主线程)。</summary>
    public static bool SaveState(string dataFolder, int slot, out string message, bool allowUnsafe = false)
    {
        _ = allowUnsafe; // MM2R 的宿主不限制保存点；保留可选参数以兼容已有的调用方。
        try
        {
            if (!LibRecomp.Savestate.Capture(out byte[] snapshot, out string captureMessage))
            {
                message = "即时存档捕获失败: " + captureMessage;
                return false;
            }

            LibRecomp.BackedUpFile.Write(StatePathOf(dataFolder, slot), snapshot);
            message = $"已保存到槽位 {slot}(内存即时存档,{snapshot.Length / 1024} KB)。";
            return true;
        }
        catch (Exception e)
        {
            message = "即时存档保存失败: " + e.Message;
            return false;
        }
    }

    public static bool Exists(string dataFolder, int slot) => File.Exists(PathOf(dataFolder, slot));

    public static bool Save(string dataFolder, int slot, out string message) =>
        Save(dataFolder, DefaultGameId, slot, out message);

    /// <summary>把当前内存中的电池存档刷盘后复制到槽位。</summary>
    public static bool Save(string dataFolder, string gameId, int slot, out string message)
    {
        try
        {
            if (!LibRecomp.Game.FlushSave())
            {
                message = "当前没有可保存的电池存档：需要先在游戏内记忆中心存档。";
                return false;
            }

            string source = LibRecomp.Game.GetSavePath(gameId);
            if (!File.Exists(source))
            {
                message = $"找不到电池存档 {Path.GetFileName(source)}，保存失败。";
                return false;
            }

            LibRecomp.BackedUpFile.Write(PathOf(dataFolder, slot), File.ReadAllBytes(source));
            message = $"已保存到槽位 {slot}（电池存档：游戏内存档点进度）。";
            return true;
        }
        catch (Exception e)
        {
            message = "保存失败: " + e.Message;
            return false;
        }
    }

    public static bool Load(string dataFolder, int slot, out string message) =>
        Load(dataFolder, DefaultGameId, slot, out message);

    /// <summary>把槽位文件导入为当前电池存档(调用方负责重启游戏生效)。</summary>
    public static bool Load(string dataFolder, string gameId, int slot, out string message)
    {
        try
        {
            string path = PathOf(dataFolder, slot);
            if (!File.Exists(path))
            {
                message = $"槽位 {slot} 还没有存档。";
                return false;
            }

            if (!LibRecomp.Game.ImportSave(path, gameId, out string info))
            {
                message = "读档失败: " + info;
                return false;
            }

            message = $"已从槽位 {slot} 读档，正在重启游戏…";
            return true;
        }
        catch (Exception e)
        {
            message = "读档失败: " + e.Message;
            return false;
        }
    }
}
