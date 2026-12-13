using System.Text;

namespace RePKGStudio.Core;

public static class PkgReader
{
    public static List<PkgEntry> ReadEntries(string pkgPath, out string pkgVersion)
    {
        using var fs = new FileStream(pkgPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
        return ReadEntries(fs, out pkgVersion);
    }

    public static List<PkgEntry> ReadEntries(Stream stream, out string pkgVersion)
    {
        using var br = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        pkgVersion = ReadLengthPrefixedString(br, 64);
        if (!pkgVersion.StartsWith("PKGV", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"不支持的 PKG 文件头: {pkgVersion}");

        int count = br.ReadInt32();
        if (count < 0 || count > 200_000)
            throw new InvalidDataException($"异常的 PKG 条目数量: {count}");

        var rawEntries = new List<(string path, int relOffset, int len)>(count);
        for (int i = 0; i < count; i++)
        {
            string entryPath = ReadLengthPrefixedString(br, 1024);
            int relOffset = br.ReadInt32();
            int length = br.ReadInt32();
            rawEntries.Add((entryPath, relOffset, length));
        }

        long baseOffset = stream.Position;
        var entries = new List<PkgEntry>(count);
        foreach (var (path, relOffset, len) in rawEntries)
        {
            entries.Add(new PkgEntry
            {
                FullPath = path.Replace('\\', '/'),
                AbsoluteOffset = baseOffset + (uint)relOffset,
                Length = len
            });
        }

        return entries;
    }

    public static byte[] ReadEntryBytes(FileStream fs, PkgEntry entry)
    {
        if (entry.Length <= 0) return Array.Empty<byte>();
        fs.Seek(entry.AbsoluteOffset, SeekOrigin.Begin);
        byte[] buf = new byte[entry.Length];
        int total = 0;
        while (total < entry.Length)
        {
            int read = fs.Read(buf, total, entry.Length - total);
            if (read <= 0) break;
            total += read;
        }
        return buf;
    }

    public static byte[] ReadEntryPrefix(FileStream fs, PkgEntry entry, int maxBytes = 128)
    {
        int toRead = Math.Min(entry.Length, maxBytes);
        if (toRead <= 0) return Array.Empty<byte>();
        fs.Seek(entry.AbsoluteOffset, SeekOrigin.Begin);
        byte[] buf = new byte[toRead];
        int total = 0;
        while (total < toRead)
        {
            int read = fs.Read(buf, total, toRead - total);
            if (read <= 0) break;
            total += read;
        }
        return buf;
    }

    private static string ReadLengthPrefixedString(BinaryReader br, int maxBytes)
    {
        int len = br.ReadInt32();
        if (len < 0 || len > maxBytes)
            throw new InvalidDataException($"字符串长度超出范围: {len}");
        if (len == 0) return "";
        byte[] bytes = br.ReadBytes(len);
        return Encoding.UTF8.GetString(bytes);
    }
}
