using System.Buffers.Binary;
using System.Text;

namespace TaxFlow.Desktop.Core.Documents
{
    /// <summary>
    /// Reads the target path of a Windows shortcut (.lnk, [MS-SHLLINK]) without COM: only the
    /// LinkInfo block (local path or network share + suffix). Every offset is bounds-checked;
    /// anything unexpected gives null.
    /// </summary>
    public static class LnkParser
    {
        private const int HeaderSize = 0x4C;
        private const uint HasLinkTargetIdList = 0x01;
        private const uint HasLinkInfo = 0x02;
        private const uint VolumeIdAndLocalBasePath = 0x01;
        private const uint CommonNetworkRelativeLinkAndPathSuffix = 0x02;

        public static string? TryGetTarget(ReadOnlySpan<byte> data)
        {
            try
            {
                if (data.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(data) != HeaderSize) return null;
                var flags = BinaryPrimitives.ReadUInt32LittleEndian(data[0x14..]);
                var offset = HeaderSize;

                if ((flags & HasLinkTargetIdList) != 0)
                    offset += 2 + BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
                if ((flags & HasLinkInfo) == 0 || offset + 0x1C > data.Length) return null;

                var info = data[offset..];
                var infoSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(info);
                if (infoSize < 0x1C || infoSize > info.Length) return null;
                info = info[..infoSize];

                var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(info[4..]);
                var infoFlags = BinaryPrimitives.ReadUInt32LittleEndian(info[8..]);
                var localBaseOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[0x10..]);
                var networkOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[0x14..]);
                var suffixOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[0x18..]);
                var unicode = headerSize >= 0x24;

                string? suffix;
                if (unicode)
                {
                    suffix = ReadUnicode(info, (int)BinaryPrimitives.ReadUInt32LittleEndian(info[0x20..])) ?? ReadAnsi(info, suffixOffset);
                }
                else suffix = ReadAnsi(info, suffixOffset);

                if ((infoFlags & VolumeIdAndLocalBasePath) != 0)
                {
                    var basePath = (unicode ? ReadUnicode(info, (int)BinaryPrimitives.ReadUInt32LittleEndian(info[0x1C..])) : null)
                                   ?? ReadAnsi(info, localBaseOffset);
                    return basePath is null ? null : Combine(basePath, suffix);
                }

                if ((infoFlags & CommonNetworkRelativeLinkAndPathSuffix) != 0 && networkOffset > 0 && networkOffset + 0x14 <= info.Length)
                {
                    var network = info[networkOffset..];
                    var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(network);
                    if (size < 0x14 || size > network.Length) return null;
                    network = network[..size];
                    var netNameOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(network[8..]);
                    var netName = netNameOffset > 0x14 && size >= 0x1C
                        ? ReadUnicode(network, (int)BinaryPrimitives.ReadUInt32LittleEndian(network[0x14..]))
                        : ReadAnsi(network, netNameOffset);
                    return netName is null ? null : Combine(netName, suffix);
                }
                return null;
            }
            catch (ArgumentOutOfRangeException)
            {
                return null; // malformed shortcut
            }
        }

        private static string Combine(string basePath, string? suffix) =>
            string.IsNullOrEmpty(suffix) ? basePath : basePath.TrimEnd('\\') + "\\" + suffix;

        private static string? ReadAnsi(ReadOnlySpan<byte> block, int offset)
        {
            if (offset <= 0 || offset >= block.Length) return null;
            var rest = block[offset..];
            var end = rest.IndexOf((byte)0);
            if (end < 0) return null;
            // ANSI code page of the machine; Latin-1 covers Dutch names.
            return Encoding.Latin1.GetString(rest[..end]);
        }

        private static string? ReadUnicode(ReadOnlySpan<byte> block, int offset)
        {
            if (offset <= 0 || offset >= block.Length - 1) return null;
            var rest = block[offset..];
            for (var i = 0; i + 1 < rest.Length; i += 2)
                if (rest[i] == 0 && rest[i + 1] == 0)
                    return Encoding.Unicode.GetString(rest[..i]);
            return null;
        }
    }
}
