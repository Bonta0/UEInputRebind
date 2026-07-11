using System.Text;

namespace UEInputRebind;

// Renames entries in the name table of a cooked UE 5.1 .uasset. FNames in the
// export data (.uexp) reference the table by index, so renaming a string re-keys
// every use of it without touching the export data. The package summary offsets
// and the export map's serial offsets are fixed up for the size delta.
//
// Both per-entry hash algorithms are verified against every existing entry before
// anything is rewritten, which also validates the summary parse itself.
internal class UAssetNames
{
    // Just the package's name table, in index order (FNames in export data
    // reference it by index).
    public static List<string> ReadNames(byte[] uasset)
    {
        using var reader = new BinaryReader(new MemoryStream(uasset));
        Expect(reader.ReadUInt32() == 0x9E2A83C1, "not a .uasset package");
        Expect(reader.ReadInt32() == -8, "unsupported package legacy version");
        reader.BaseStream.Position += 16; // legacy UE3, UE4, UE5, licensee versions
        var customVersionCount = reader.ReadInt32();
        reader.BaseStream.Position += customVersionCount * 20L;
        reader.ReadInt32(); // total header size
        ReadFString(reader); // package name
        reader.ReadUInt32(); // package flags
        var nameCount = reader.ReadInt32();
        reader.BaseStream.Position = reader.ReadInt32();

        List<string> names = [];
        for (var i = 0; i < nameCount; i++)
        {
            names.Add(ReadFString(reader));
            reader.ReadUInt32(); // hashes
        }
        return names;
    }

    public static (byte[] Data, List<(string From, string To)> Changes) RenameNames(byte[] uasset, Dictionary<string, string> renames)
    {
        using var reader = new BinaryReader(new MemoryStream(uasset));

        // FPackageFileSummary, cooked UE 5.1 layout. Offset fields that need fixing
        // up when the name table grows are collected with their byte positions.
        Expect(reader.ReadUInt32() == 0x9E2A83C1, "not a .uasset package");
        Expect(reader.ReadInt32() == -8, "unsupported package legacy version");
        reader.ReadInt32(); // legacy UE3 version
        reader.ReadInt32(); // FileVersionUE4 (0 when saved unversioned)
        reader.ReadInt32(); // FileVersionUE5
        reader.ReadInt32(); // FileVersionLicenseeUE
        var customVersionCount = reader.ReadInt32();
        reader.BaseStream.Position += customVersionCount * 20L;

        List<long> offsetFieldPositions = []; // positions of i32 fields holding absolute offsets
        var totalHeaderSizePosition = reader.BaseStream.Position;
        var totalHeaderSize = reader.ReadInt32();
        ReadFString(reader); // package name
        var packageFlags = reader.ReadUInt32();
        Expect((packageFlags & 0x80000000) != 0, "package is not cooked (PKG_FilterEditorOnly not set)");
        var nameCount = reader.ReadInt32();
        var nameOffsetPosition = reader.BaseStream.Position;
        var nameOffset = reader.ReadInt32();
        reader.ReadInt32(); // soft object paths count
        offsetFieldPositions.Add(reader.BaseStream.Position);
        reader.ReadInt32(); // soft object paths offset
        reader.ReadInt32(); // gatherable text data count
        offsetFieldPositions.Add(reader.BaseStream.Position);
        reader.ReadInt32(); // gatherable text data offset
        var exportCount = reader.ReadInt32();
        offsetFieldPositions.Add(reader.BaseStream.Position);
        var exportOffset = reader.ReadInt32();
        reader.ReadInt32(); // import count
        offsetFieldPositions.Add(reader.BaseStream.Position);
        reader.ReadInt32(); // import offset
        offsetFieldPositions.Add(reader.BaseStream.Position);
        reader.ReadInt32(); // depends offset
        reader.ReadInt32(); // soft package references count
        offsetFieldPositions.Add(reader.BaseStream.Position);
        reader.ReadInt32(); // soft package references offset
        offsetFieldPositions.Add(reader.BaseStream.Position);
        reader.ReadInt32(); // searchable names offset
        offsetFieldPositions.Add(reader.BaseStream.Position);
        reader.ReadInt32(); // thumbnail table offset
        reader.ReadBytes(16); // package guid
        var generationCount = reader.ReadInt32();
        reader.BaseStream.Position += generationCount * 8L;
        SkipEngineVersion(reader); // saved by
        SkipEngineVersion(reader); // compatible with
        reader.ReadUInt32(); // compression flags
        Expect(reader.ReadInt32() == 0, "compressed chunks are not supported");
        reader.ReadUInt32(); // package source
        Expect(reader.ReadInt32() == 0, "additional packages to cook are not supported");
        offsetFieldPositions.Add(reader.BaseStream.Position);
        reader.ReadInt32(); // asset registry data offset
        var bulkDataStartOffsetPosition = reader.BaseStream.Position;
        var bulkDataStartOffset = reader.ReadInt64();
        offsetFieldPositions.Add(reader.BaseStream.Position);
        reader.ReadInt32(); // world tile info data offset
        var chunkIdCount = reader.ReadInt32();
        reader.BaseStream.Position += chunkIdCount * 4L;
        reader.ReadInt32(); // preload dependency count
        offsetFieldPositions.Add(reader.BaseStream.Position);
        reader.ReadInt32(); // preload dependency offset
        reader.ReadInt32(); // names referenced from export data count
        var payloadTocOffsetPosition = reader.BaseStream.Position;
        var payloadTocOffset = reader.ReadInt64();

        // Name table: FString + u16 non-case-preserving hash + u16 case-preserving hash
        reader.BaseStream.Position = nameOffset;
        List<string> names = [];
        for (var i = 0; i < nameCount; i++)
        {
            var name = ReadFString(reader);
            var nonCaseHash = reader.ReadUInt16();
            var caseHash = reader.ReadUInt16();
            Expect(nonCaseHash == NonCasePreservingHash(name) && caseHash == CasePreservingHash(name),
                $"hash mismatch for name \"{name}\" — name table layout or hash algorithm misread");
            names.Add(name);
        }
        var nameTableEnd = reader.BaseStream.Position;

        // Apply the renames and rebuild the table
        List<(string From, string To)> changes = [];
        var newTable = new MemoryStream();
        using var tableWriter = new BinaryWriter(newTable);
        List<string> renamed = [];
        foreach (var name in names)
        {
            var newName = renames.GetValueOrDefault(name, name);
            if (newName != name)
            {
                changes.Add((name, newName));
            }
            renamed.Add(newName);
            WriteFString(tableWriter, newName);
            tableWriter.Write(NonCasePreservingHash(newName));
            tableWriter.Write(CasePreservingHash(newName));
        }
        Expect(renamed.Distinct(StringComparer.OrdinalIgnoreCase).Count() == renamed.Count,
            "renaming would produce duplicate name table entries");

        if (changes.Count == 0)
        {
            return (uasset, changes);
        }

        var delta = (int)(newTable.Length - (nameTableEnd - nameOffset));

        var output = new MemoryStream();
        output.Write(uasset, 0, nameOffset);
        newTable.WriteTo(output);
        output.Write(uasset, (int)nameTableEnd, (int)(uasset.Length - nameTableEnd));
        var data = output.ToArray();

        void FixInt32(long position)
        {
            var value = BitConverter.ToInt32(data, (int)position);
            if (value > nameOffset)
            {
                BitConverter.GetBytes(value + delta).CopyTo(data, (int)position);
            }
        }

        FixInt32(totalHeaderSizePosition);
        foreach (var position in offsetFieldPositions)
        {
            FixInt32(position);
        }
        if (bulkDataStartOffset > 0)
        {
            BitConverter.GetBytes(bulkDataStartOffset + delta).CopyTo(data, (int)bulkDataStartOffsetPosition);
        }
        if (payloadTocOffset > 0)
        {
            BitConverter.GetBytes(payloadTocOffset + delta).CopyTo(data, (int)payloadTocOffsetPosition);
        }

        // Export map: fix each record's i64 serial offset (absolute, export data
        // starts right at the header end so the first record pins the column).
        var exportRecordEnd = offsetFieldPositions
            .Select(p => BitConverter.ToInt32(uasset, (int)p))
            .Where(v => v > exportOffset)
            .Min();
        var recordSize = (exportRecordEnd - exportOffset) / exportCount;
        Expect(recordSize * exportCount == exportRecordEnd - exportOffset, "export map size is not a whole number of records");
        var serialOffsetColumn = -1;
        for (var column = 0; column + 8 <= recordSize; column += 4)
        {
            if (BitConverter.ToInt64(uasset, exportOffset + column) != totalHeaderSize)
            {
                continue;
            }
            var plausible = true;
            var previous = long.MinValue;
            for (var i = 0; i < exportCount && plausible; i++)
            {
                var value = BitConverter.ToInt64(uasset, exportOffset + i * recordSize + column);
                plausible = value > previous && value >= totalHeaderSize;
                previous = value;
            }
            if (plausible)
            {
                Expect(serialOffsetColumn < 0, "ambiguous export serial offset column");
                serialOffsetColumn = column;
            }
        }
        Expect(serialOffsetColumn >= 0, "export serial offset column not found");
        for (var i = 0; i < exportCount; i++)
        {
            var position = exportOffset + delta + i * recordSize + serialOffsetColumn;
            var value = BitConverter.ToInt64(data, position);
            BitConverter.GetBytes(value + delta).CopyTo(data, position);
        }

        return (data, changes);
    }

    // FCrc::Strihash_DEPRECATED truncated to u16: case-insensitive, one table step
    // per character (low byte of the uppercased char, matching the cooker's ANSI
    // path — all name-table keys are ASCII), MSB-first table for poly 0x04C11DB7.
    private static ushort NonCasePreservingHash(string value)
    {
        var hash = 0u;
        foreach (var ch in value)
        {
            var upper = (byte)char.ToUpperInvariant(ch);
            hash = ((hash >> 8) & 0x00FFFFFF) ^ DeprecatedCrcTable[(hash ^ upper) & 0xFF];
        }
        return (ushort)hash;
    }

    // FCrc::StrCrc32 truncated to u16: standard reflected CRC-32, four steps per
    // character (characters are hashed as 32-bit values).
    private static ushort CasePreservingHash(string value)
    {
        var crc = 0xFFFFFFFF;
        foreach (var ch in value)
        {
            var bits = (uint)ch;
            for (var i = 0; i < 4; i++)
            {
                crc = (crc >> 8) ^ Crc32Table[(crc ^ bits) & 0xFF];
                bits >>= 8;
            }
        }
        return (ushort)~crc;
    }

    private static readonly uint[] Crc32Table = BuildCrcTable(reflected: true);
    private static readonly uint[] DeprecatedCrcTable = BuildCrcTable(reflected: false);

    private static uint[] BuildCrcTable(bool reflected)
    {
        var table = new uint[256];
        for (var i = 0u; i < 256; i++)
        {
            var value = reflected ? i : i << 24;
            for (var bit = 0; bit < 8; bit++)
            {
                value = reflected
                    ? (value >> 1) ^ ((value & 1) != 0 ? 0xEDB88320 : 0u)
                    : (value << 1) ^ ((value & 0x80000000) != 0 ? 0x04C11DB7 : 0u);
            }
            table[i] = value;
        }
        return table;
    }

    private static void SkipEngineVersion(BinaryReader reader)
    {
        reader.BaseStream.Position += 10; // major, minor, patch u16 + changelist u32
        ReadFString(reader); // branch
    }

    private static string ReadFString(BinaryReader reader)
    {
        var length = reader.ReadInt32();
        if (length == 0)
        {
            return "";
        }
        if (length > 0)
        {
            var bytes = reader.ReadBytes(length);
            return Encoding.ASCII.GetString(bytes, 0, length - 1);
        }
        var utf16 = reader.ReadBytes(-length * 2);
        return Encoding.Unicode.GetString(utf16, 0, utf16.Length - 2);
    }

    private static void WriteFString(BinaryWriter writer, string value)
    {
        if (value.Length == 0)
        {
            writer.Write(0);
        }
        else if (value.All(char.IsAscii))
        {
            writer.Write(value.Length + 1);
            writer.Write(Encoding.ASCII.GetBytes(value));
            writer.Write((byte)0);
        }
        else
        {
            writer.Write(-(value.Length + 1));
            writer.Write(Encoding.Unicode.GetBytes(value));
            writer.Write((ushort)0);
        }
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }
}
