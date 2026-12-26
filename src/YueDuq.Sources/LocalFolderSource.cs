using System.Runtime.CompilerServices;
using System.Threading.Channels;
using YueDuq.Core.Models;

namespace YueDuq.Sources;

/// <summary>本地文件夹内容源：递归枚举受支持的书籍文件。</summary>
public sealed class LocalFolderSource : IStorageSource
{
    public LocalFolderSource(
        string path,
        string? name = null,
        SourceKind kind = SourceKind.LocalFolder,
        bool enabled = true)
    {
        Path = System.IO.Path.GetFullPath(path);
        Name = string.IsNullOrWhiteSpace(name) ? GetDefaultName(Path) : name;
        Kind = kind;
        Enabled = enabled;
    }

    public string Name { get; }

    public SourceKind Kind { get; }

    public string Path { get; }

    public bool Enabled { get; }

    public async IAsyncEnumerable<string> EnumerateBookFilesAsync(
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        // 用后台线程执行同步目录遍历，避免阻塞调用方（如 UI 线程）
        var channel = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = true,
        });

        _ = Task.Run(() =>
        {
            try
            {
                foreach (var file in EnumerateBookFiles())
                {
                    ct.ThrowIfCancellationRequested();
                    channel.Writer.TryWrite(file);
                }
                channel.Writer.Complete();
            }
            catch (Exception ex)
            {
                channel.Writer.Complete(ex);
            }
        }, CancellationToken.None);

        await foreach (var file in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            yield return file;
        }
    }

    /// <summary>同步递归枚举（跳过隐藏目录 / __MACOSX / 无权访问目录），按目录深度优先。</summary>
    public IEnumerable<string> EnumerateBookFiles()
    {
        var stack = new Stack<string>();
        stack.Push(Path);

        while (stack.Count > 0)
        {
            var dir = stack.Pop();

            string[] files;
            try
            {
                files = Directory.GetFiles(dir);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (var file in files)
            {
                var extension = System.IO.Path.GetExtension(file);
                if (BookFormatExtensions.SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
                {
                    yield return file;
                }
            }

            string[] subDirs;
            try
            {
                subDirs = Directory.GetDirectories(dir);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (var subDir in subDirs)
            {
                var dirName = System.IO.Path.GetFileName(subDir);
                if (dirName.StartsWith('.') ||
                    dirName.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                stack.Push(subDir);
            }
        }
    }

    private static string GetDefaultName(string fullPath)
    {
        var trimmed = fullPath.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
        var name = System.IO.Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? fullPath : name;
    }
}
