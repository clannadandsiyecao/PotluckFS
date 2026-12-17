using System.Security.Cryptography;
using System.Text;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;

namespace PotluckFS.Windows;

public sealed record DirectoryStats(int FileCount, long TotalBytes);
public sealed record CopyProgress(int FilesDone, long BytesDone, int FilesTotal, long BytesTotal, string CurrentFile);

public static class FileOps
{
    public static DirectoryStats GetStats(string root)
    {
        if (!Directory.Exists(root)) return new DirectoryStats(0, 0);
        int files = 0;
        long bytes = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            try
            {
                files++;
                bytes += new FileInfo(file).Length;
            }
            catch { }
        }
        return new DirectoryStats(files, bytes);
    }

    public static string Sha256(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1024 * 128, FileOptions.SequentialScan);
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(stream);
        return Convert.ToHexString(hash);
    }

    public static async Task CopyDirectoryManagedAsync(string source, string destination, IProgress<CopyProgress>? progress, CancellationToken ct)
    {
        var stats = GetStats(source);
        int doneFiles = 0;
        long doneBytes = 0;
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(source, file);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var length = new FileInfo(file).Length;
            progress?.Report(new CopyProgress(doneFiles, doneBytes, stats.FileCount, stats.TotalBytes, relative));
            await using (var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1024 * 128, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 128, FileOptions.Asynchronous))
            {
                await src.CopyToAsync(dst, ct);
            }
            try { File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(file)); } catch { }
            doneFiles++;
            doneBytes += length;
            progress?.Report(new CopyProgress(doneFiles, doneBytes, stats.FileCount, stats.TotalBytes, relative));
        }
    }

    public static (bool Equal, string Message) VerifyDirectories(string source, string destination, bool fullHash)
    {
        if (!Directory.Exists(source) || !Directory.Exists(destination))
            return (false, "源目录或目标目录不存在。");

        var sourceFiles = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(source, f)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        var destFiles = Directory.EnumerateFiles(destination, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(destination, f)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();

        if (sourceFiles.Count != destFiles.Count)
            return (false, $"文件数量不一致：源 {sourceFiles.Count}，目标 {destFiles.Count}。");
        if (!sourceFiles.SequenceEqual(destFiles, StringComparer.OrdinalIgnoreCase))
            return (false, "目录内文件列表不一致。");

        foreach (var relative in sourceFiles)
        {
            var s = Path.Combine(source, relative);
            var d = Path.Combine(destination, relative);
            var si = new FileInfo(s);
            var di = new FileInfo(d);
            if (si.Length != di.Length) return (false, $"文件大小不一致：{relative}");
            if (fullHash)
            {
                if (!string.Equals(Sha256(s), Sha256(d), StringComparison.OrdinalIgnoreCase))
                    return (false, $"SHA-256 不一致：{relative}");
            }
        }
        return (true, $"校验通过：{sourceFiles.Count} 个文件" + (fullHash ? "，SHA-256 全部一致。" : "，快速校验一致。"));
    }

    public static void TryDeleteDirectory(string path)
    {
        if (!Directory.Exists(path)) return;
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                Directory.Delete(path);
                return;
            }
        }
        catch { }
        Directory.Delete(path, true);
    }
}