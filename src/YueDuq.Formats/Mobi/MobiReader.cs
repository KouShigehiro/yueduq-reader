using System.Text;

namespace YueDuq.Formats.Mobi;

/// <summary>MOBI 解析结果。</summary>
public sealed class MobiData
{
    public string Title { get; set; } = "";

    public string? Author { get; set; }

    public string? Publisher { get; set; }

    public string? Description { get; set; }

    public string? Isbn { get; set; }

    /// <summary>解压后的 HTML 正文（原始标记语言）。</summary>
    public string Html { get; set; } = "";

    public byte[]? CoverImage { get; set; }

    /// <summary>纯 KF8 / AZW3（MOBI version 8），本地解析不支持，需 Calibre 转换。</summary>
    public bool IsKf8Only { get; set; }

    /// <summary>存在 KF8 边界（混合文件），已按 MOBI7 主体解析。</summary>
    public bool HasKf8Part { get; set; }
}

/// <summary>
/// 自研 MOBI 解析器：PDB 容器 + PalmDOC 头 + MOBI 头 + EXTH 元数据 + PalmDOC 文本解压。
/// 算法参考 MobileRead Wiki 与 KindleUnpack。
/// </summary>
public static class MobiReader
{
    private const int PalmDocHeaderSize = 16;
    private const uint ExthFlag = 0x40;
    private const uint NoOffset = 0xFFFFFFFF;

    private static bool _encodingProviderRegistered;
    private static readonly object EncodingLock = new();

    public static MobiData Read(string filePath)
    {
        EnsureEncodingProvider();

        var bytes = File.ReadAllBytes(filePath);
        if (bytes.Length < 78 + 8)
        {
            throw new InvalidDataException("文件太小，不是有效的 MOBI 文件。");
        }

        // ---------- PDB 容器 ----------
        int recordCount = ReadUInt16BE(bytes, 76);
        if (recordCount <= 0 || 78 + recordCount * 8 > bytes.Length)
        {
            throw new InvalidDataException("PDB 记录表无效，不是有效的 MOBI 文件。");
        }

        var offsets = new int[recordCount + 1];
        for (int i = 0; i < recordCount; i++)
        {
            offsets[i] = ReadInt32BE(bytes, 78 + i * 8);
        }
        offsets[recordCount] = bytes.Length;

        validateOffsets(offsets);
        static void validateOffsets(int[] offs)
        {
            for (int i = 0; i < offs.Length - 1; i++)
            {
                if (offs[i] < 0 || offs[i] > offs[i + 1] || offs[i + 1] > offs[^1])
                {
                    throw new InvalidDataException("PDB 记录偏移无效。");
                }
            }
        }

        var record0 = bytes.AsSpan(offsets[0], offsets[1] - offsets[0]);
        if (record0.Length < PalmDocHeaderSize)
        {
            throw new InvalidDataException("MOBI 记录 0 长度不足。");
        }

        // ---------- PalmDOC 头 ----------
        int compression = ReadUInt16BE(record0, 0);
        int textLength = ReadInt32BE(record0, 4);
        int textRecordCount = ReadUInt16BE(record0, 8);

        bool hasMobiHeader = record0.Length >= 20
            && record0[16] == (byte)'M' && record0[17] == (byte)'O'
            && record0[18] == (byte)'B' && record0[19] == (byte)'I';

        int headerLength = 0;
        int version = 0;
        int codePage = 1252;
        int minVersion = 0;
        long titleOffset = 0;
        long titleLength = 0;
        int firstResource = -1;
        uint exthFlags = 0;

        if (hasMobiHeader)
        {
            headerLength = ReadInt32BE(record0, 0x14);
            codePage = ReadInt32BE(record0, 0x1C);
            version = ReadInt32BE(record0, 0x24);
            titleOffset = ReadUInt32BE(record0, 0x54);
            titleLength = ReadUInt32BE(record0, 0x58);
            minVersion = ReadInt32BE(record0, 0x68);
            firstResource = ReadInt32BE(record0, 0x6C);
            exthFlags = ReadUInt32BE(record0, 0x80);
        }

        var encoding = codePage == 65001
            ? new UTF8Encoding(false)
            : Encoding.GetEncoding(1252);

        var result = new MobiData
        {
            IsKf8Only = hasMobiHeader && version == 8,
        };

        // ---------- 标题 ----------
        if (hasMobiHeader && titleOffset > 0 && titleLength > 0
            && titleOffset + titleLength <= record0.Length)
        {
            result.Title = encoding
                .GetString(record0.Slice((int)titleOffset, (int)titleLength))
                .Trim('\0', ' ')
                .Trim();
        }

        // ---------- EXTH 元数据 ----------
        uint coverOffset = NoOffset;
        if (hasMobiHeader && (exthFlags & ExthFlag) != 0)
        {
            ParseExth(record0, headerLength + PalmDocHeaderSize, encoding, result, ref coverOffset);
        }

        if (string.IsNullOrWhiteSpace(result.Title))
        {
            result.Title = Path.GetFileNameWithoutExtension(filePath);
        }

        // ---------- 封面 ----------
        if (!result.IsKf8Only && coverOffset != NoOffset && firstResource > 0)
        {
            int coverRecord = firstResource + (int)coverOffset;
            result.CoverImage =
                TryReadImageRecord(bytes, offsets, coverRecord)
                ?? TryReadImageRecord(bytes, offsets, coverRecord - 1)
                ?? TryReadImageRecord(bytes, offsets, coverRecord + 1);
        }

        // ---------- 正文 ----------
        if (!result.IsKf8Only && textRecordCount > 0 && textLength > 0)
        {
            result.Html = DecompressText(bytes, offsets, record0, textRecordCount, textLength, compression, headerLength, minVersion, encoding);
        }

        return result;
    }

    private static void ParseExth(
        ReadOnlySpan<byte> record0,
        int exthStart,
        Encoding encoding,
        MobiData result,
        ref uint coverOffset)
    {
        if (exthStart < 0 || exthStart + 12 > record0.Length) return;
        if (record0[exthStart] != (byte)'E' || record0[exthStart + 1] != (byte)'X'
            || record0[exthStart + 2] != (byte)'T' || record0[exthStart + 3] != (byte)'H')
        {
            return;
        }

        int itemCount = ReadInt32BE(record0, exthStart + 8);
        int position = exthStart + 12;

        for (int i = 0; i < itemCount && position + 8 <= record0.Length; i++)
        {
            uint type = ReadUInt32BE(record0, position);
            int size = ReadInt32BE(record0, position + 4);
            if (size < 8 || position + size > record0.Length) break;

            var value = record0.Slice(position + 8, size - 8);

            switch (type)
            {
                case 100:
                    result.Author = Decode(value, encoding);
                    break;
                case 101:
                    result.Publisher = Decode(value, encoding);
                    break;
                case 103:
                    result.Description = Decode(value, encoding);
                    break;
                case 104:
                    result.Isbn = Decode(value, encoding);
                    break;
                case 503:
                    var updated = Decode(value, encoding);
                    if (!string.IsNullOrWhiteSpace(updated)) result.Title = updated;
                    break;
                case 121:
                    if (size == 12)
                    {
                        uint boundary = ReadUInt32BE(record0, position + 8);
                        result.HasKf8Part = boundary != NoOffset;
                    }
                    break;
                case 201:
                    if (size == 12)
                    {
                        coverOffset = ReadUInt32BE(record0, position + 8);
                    }
                    break;
            }

            position += size;
        }

        static string? Decode(ReadOnlySpan<byte> value, Encoding encoding)
        {
            var text = encoding.GetString(value).Trim('\0', ' ').Trim();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
    }

    private static string DecompressText(
        byte[] bytes,
        int[] offsets,
        ReadOnlySpan<byte> record0,
        int textRecordCount,
        int textLength,
        int compression,
        int headerLength,
        int minVersion,
        Encoding encoding)
    {
        // 每条文本记录末尾的 trailer（索引 / 多字节字符等）
        int extraFlags = 0;
        if (headerLength >= 0xE4 && minVersion >= 5 && 0xF2 + 2 <= record0.Length)
        {
            extraFlags = ReadUInt16BE(record0, 0xF2);
        }

        bool multibyte = (extraFlags & 1) != 0;
        int trailerCount = 0;
        for (int f = extraFlags >> 1; f != 0; f >>= 1)
        {
            if ((f & 1) != 0) trailerCount++;
        }

        using var output = new MemoryStream(Math.Min(textLength, 32 * 1024 * 1024) + 1024);

        for (int i = 1; i <= textRecordCount; i++)
        {
            if (i >= offsets.Length - 1) break;

            var record = bytes.AsSpan(offsets[i], offsets[i + 1] - offsets[i]).ToArray();
            record = TrimTrailingDataEntries(record, trailerCount, multibyte);

            byte[] chunk = compression switch
            {
                1 => record,
                2 => DecompressPalmDoc(record),
                0x4448 => throw new NotSupportedException("HUFF/CDIC 压缩的 MOBI 暂不支持，请安装 Calibre 后重试。"),
                _ => throw new NotSupportedException($"未知的 MOBI 压缩类型：0x{compression:X}"),
            };

            output.Write(chunk);

            if (output.Length >= textLength) break;
        }

        var raw = output.ToArray();
        if (raw.Length > textLength && textLength > 0)
        {
            raw = raw[..textLength];
        }

        return encoding.GetString(raw);
    }

    /// <summary>移除文本记录尾部的 trailer 数据（KindleUnpack 算法）。</summary>
    private static byte[] TrimTrailingDataEntries(byte[] record, int trailerCount, bool multibyte)
    {
        int length = record.Length;

        for (int i = 0; i < trailerCount; i++)
        {
            int size = GetSizeOfTrailingDataEntry(record.AsSpan(0, length));
            if (size <= 0 || size > length) break;
            length -= size;
        }

        if (multibyte && length > 0)
        {
            int size = (record[length - 1] & 3) + 1;
            if (size <= length) length -= size;
        }

        return length == record.Length ? record : record[..length];
    }

    /// <summary>读取尾部变长条目长度（从后 4 字节内解析，高位置位处为起点）。</summary>
    private static int GetSizeOfTrailingDataEntry(ReadOnlySpan<byte> data)
    {
        int num = 0;
        int start = Math.Max(0, data.Length - 4);
        for (int i = start; i < data.Length; i++)
        {
            byte v = data[i];
            if ((v & 0x80) != 0) num = 0;
            num = (num << 7) | (v & 0x7F);
        }
        return num;
    }

    /// <summary>PalmDOC LZ77 解压（compression == 2）。</summary>
    public static byte[] DecompressPalmDoc(byte[] input)
    {
        using var output = new MemoryStream(input.Length * 3);

        int position = 0;
        while (position < input.Length)
        {
            int c = input[position++];

            if (c == 0)
            {
                output.WriteByte(0);
            }
            else if (c >= 1 && c <= 8)
            {
                int count = Math.Min(c, input.Length - position);
                output.Write(input, position, count);
                position += c;
            }
            else if (c < 128)
            {
                output.WriteByte((byte)c);
            }
            else if (c < 192)
            {
                output.WriteByte((byte)' ');
                output.WriteByte((byte)(c ^ 0x80));
            }
            else
            {
                if (position >= input.Length) break;
                int c2 = (c << 8) | input[position++];
                int distance = (c2 >> 3) & 0x07FF;
                int count = (c2 & 7) + 3;

                // 在循环外取一次底层缓冲区，避免每次复制都调用 GetBuffer
                var buffer = output.GetBuffer();
                long length = output.Length;
                long source = length - distance;
                if (source < 0) source = 0;

                if (source + count <= length)
                {
                    // 源区间与目标区间不重叠：批量写入
                    output.Write(buffer, (int)source, count);
                }
                else
                {
                    // 重叠区间（LZ77 自引用）：逐字节复制以保证正确性
                    for (int i = 0; i < count; i++)
                    {
                        output.WriteByte(buffer[source + i]);
                    }
                }
            }
        }

        return output.ToArray();
    }

    private static byte[]? TryReadImageRecord(byte[] bytes, int[] offsets, int recordIndex)
    {
        if (recordIndex < 1 || recordIndex >= offsets.Length - 1) return null;

        var record = bytes.AsSpan(offsets[recordIndex], offsets[recordIndex + 1] - offsets[recordIndex]);
        return IsImageData(record) ? record.ToArray() : null;
    }

    private static bool IsImageData(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4) return false;

        // JPEG / PNG / GIF / BMP 魔数
        return (data[0] == 0xFF && data[1] == 0xD8)
            || (data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
            || (data[0] == 0x47 && data[1] == 0x49 && data[2] == 0x46)
            || (data[0] == 0x42 && data[1] == 0x4D);
    }

    private static void EnsureEncodingProvider()
    {
        if (_encodingProviderRegistered) return;
        lock (EncodingLock)
        {
            if (_encodingProviderRegistered) return;
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            _encodingProviderRegistered = true;
        }
    }

    private static int ReadInt32BE(ReadOnlySpan<byte> data, int offset)
        => (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];

    private static uint ReadUInt32BE(ReadOnlySpan<byte> data, int offset)
        => ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3];

    private static int ReadUInt16BE(ReadOnlySpan<byte> data, int offset)
        => (data[offset] << 8) | data[offset + 1];
}
