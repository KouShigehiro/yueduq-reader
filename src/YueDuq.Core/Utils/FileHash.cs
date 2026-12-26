using System.Buffers;
using System.Security.Cryptography;

namespace YueDuq.Core.Utils;

/// <summary>快速文件哈希：长度 + 首块 + 尾块，用于大文件去重。</summary>
public static class FileHash
{
    private const int ChunkSize = 64 * 1024;

    public static async Task<string> ComputeAsync(string filePath, CancellationToken ct = default)
    {
        await using var stream = new FileStream(
            filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
            bufferSize: 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);

        return await ComputeAsync(stream, ct).ConfigureAwait(false);
    }

    public static async Task<string> ComputeAsync(Stream stream, CancellationToken ct = default)
    {
        // IncrementalHash 支持 Span 输入；64KB 缓冲区从 ArrayPool 租用，避免 LOH 大数组分配
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(ChunkSize);
        try
        {
            long length = stream.Length;

            // 长度字节（8 字节，分配可忽略）
            sha.AppendData(BitConverter.GetBytes(length));

            int head = await ReadBlockAsync(stream, buffer, ct).ConfigureAwait(false);
            sha.AppendData(buffer.AsSpan(0, head));

            if (length > ChunkSize * 2)
            {
                stream.Seek(-ChunkSize, SeekOrigin.End);
                int tail = await ReadBlockAsync(stream, buffer, ct).ConfigureAwait(false);
                sha.AppendData(buffer.AsSpan(0, tail));
            }

            var hash = sha.GetCurrentHash();
            return Convert.ToHexStringLower(hash);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async Task<int> ReadBlockAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), ct).ConfigureAwait(false);
            if (read == 0) break;
            total += read;
        }
        return total;
    }
}
