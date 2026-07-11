using System.Security.Cryptography;
using System.Text;

namespace UEInputRebind;

// UE pak v11 (UE 5.1) index reader and single-file writer, for unencrypted paks.
// Probe() validates this implementation's understanding of the format against the
// game's own pak (index hashes, path hash algorithm, entry encoding) and returns
// the observed conventions so WriteModPak() can mimic them exactly.
internal class PakArchive
{
    private const uint PakMagic = 0x5A6F12E1;
    private const int PakVersion = 11;
    private const int FooterSize = 16 + 1 + 4 + 4 + 8 + 8 + 20 + 5 * 32; // guid, encrypted flag, magic, version, index offset/size/hash, compression method names

    public record PakFormat(
        string MountPoint,
        ulong PathHashSeed,
        bool SeedIsAdded,
        bool HashHasLeadingSlash,
        bool LocalEntryOffsetIsZero,
        bool DirIndexHasRoot,
        bool DirIndexHasParents,
        string StoredDir,
        string StoredFileName);

    private record IndexEntry(string Dir, string FileName, int EncodedOffset);

    private record DecodedEntry(long Offset, long UncompressedSize, long Size, uint CompressionMethod);

    public static PakFormat Probe(string pakPath, string probeDir, string probeFileName)
    {
        using var reader = new BinaryReader(File.OpenRead(pakPath));

        reader.BaseStream.Seek(-FooterSize, SeekOrigin.End);
        reader.ReadBytes(16); // encryption key guid
        Expect(reader.ReadByte() == 0, "pak index is encrypted");
        Expect(reader.ReadUInt32() == PakMagic, "pak magic not found at expected footer position");
        Expect(reader.ReadInt32() == PakVersion, "unexpected pak version");
        var indexOffset = reader.ReadInt64();
        var indexSize = reader.ReadInt64();
        var indexHash = reader.ReadBytes(20);

        reader.BaseStream.Position = indexOffset;
        var indexBytes = reader.ReadBytes(checked((int)indexSize));
        Expect(SHA1.HashData(indexBytes).SequenceEqual(indexHash), "primary index hash mismatch (footer layout misread)");

        using var index = new BinaryReader(new MemoryStream(indexBytes));
        var mountPoint = ReadFString(index);
        var entryCount = index.ReadInt32();
        var pathHashSeed = index.ReadUInt64();
        Expect(index.ReadInt32() != 0, "pak has no path hash index");
        var pathHashIndexOffset = index.ReadInt64();
        var pathHashIndexSize = index.ReadInt64();
        var pathHashIndexHash = index.ReadBytes(20);
        Expect(index.ReadInt32() != 0, "pak has no full directory index");
        var directoryIndexOffset = index.ReadInt64();
        var directoryIndexSize = index.ReadInt64();
        var directoryIndexHash = index.ReadBytes(20);
        var encodedSize = index.ReadInt32();
        var encoded = index.ReadBytes(encodedSize);
        var nonEncodedCount = index.ReadInt32();

        reader.BaseStream.Position = pathHashIndexOffset;
        var pathHashBytes = reader.ReadBytes(checked((int)pathHashIndexSize));
        Expect(SHA1.HashData(pathHashBytes).SequenceEqual(pathHashIndexHash), "path hash index hash mismatch");
        using var pathHashIndex = new BinaryReader(new MemoryStream(pathHashBytes));
        var pathHashCount = pathHashIndex.ReadInt32();
        Dictionary<ulong, int> pathHashes = new(pathHashCount);
        for (var i = 0; i < pathHashCount; i++)
        {
            pathHashes[pathHashIndex.ReadUInt64()] = pathHashIndex.ReadInt32();
        }

        reader.BaseStream.Position = directoryIndexOffset;
        var directoryBytes = reader.ReadBytes(checked((int)directoryIndexSize));
        Expect(SHA1.HashData(directoryBytes).SequenceEqual(directoryIndexHash), "directory index hash mismatch");
        using var directoryIndex = new BinaryReader(new MemoryStream(directoryBytes));
        var directoryCount = directoryIndex.ReadInt32();
        List<IndexEntry> samples = [];
        IndexEntry? probeEntry = null;
        var hasRootDir = false;
        var hasParentDirs = false;
        for (var i = 0; i < directoryCount; i++)
        {
            var dir = ReadFString(directoryIndex);
            var fileCount = directoryIndex.ReadInt32();
            hasRootDir |= dir == "/";
            hasParentDirs |= dir.Length > 1 && fileCount == 0;
            for (var j = 0; j < fileCount; j++)
            {
                var fileName = ReadFString(directoryIndex);
                var location = directoryIndex.ReadInt32();
                if (location < 0)
                {
                    continue; // lives in the non-encoded entry list, not useful as a sample
                }
                if (dir == probeDir && fileName == probeFileName)
                {
                    probeEntry = new(dir, fileName, location);
                }
                else if (samples.Count < 4)
                {
                    samples.Add(new(dir, fileName, location));
                }
            }
        }

        Expect(probeEntry != null, $"{probeDir}{probeFileName} not found in pak directory index");
        samples.Insert(0, probeEntry!);

        // Discover which path form and seed combination the path hash index actually uses.
        (bool SeedIsAdded, bool LeadingSlash)? hashVariant = null;
        foreach (var seedIsAdded in new[] { true, false })
        {
            foreach (var leadingSlash in new[] { false, true })
            {
                if (samples.All(s =>
                        pathHashes.TryGetValue(HashPath((leadingSlash ? "/" : "") + s.Dir + s.FileName, pathHashSeed, seedIsAdded), out var location) &&
                        location == s.EncodedOffset))
                {
                    hashVariant ??= (seedIsAdded, leadingSlash);
                }
            }
        }
        Expect(hashVariant != null, "could not reproduce the pak's path hashes with any known fnv64 variant");

        // Decode the probe file's index entry and compare it against the copy stored
        // in front of the file data to learn the local entry layout.
        var decoded = DecodeEncodedEntry(encoded, probeEntry!.EncodedOffset);
        Expect(decoded.Offset >= 0 && decoded.Offset < indexOffset && decoded.UncompressedSize > 0, "decoded entry offset/size not plausible");
        reader.BaseStream.Position = decoded.Offset;
        var localOffset = reader.ReadInt64();
        var localSize = reader.ReadInt64();
        var localUncompressedSize = reader.ReadInt64();
        var localMethod = reader.ReadUInt32();
        Expect(localSize == decoded.Size && localUncompressedSize == decoded.UncompressedSize && localMethod == decoded.CompressionMethod,
            "local entry copy does not match decoded index entry");
        Expect(localOffset == 0 || localOffset == decoded.Offset, $"unexpected local entry offset field: {localOffset}");

        return new(
            MountPoint: mountPoint,
            PathHashSeed: pathHashSeed,
            SeedIsAdded: hashVariant!.Value.SeedIsAdded,
            HashHasLeadingSlash: hashVariant.Value.LeadingSlash,
            LocalEntryOffsetIsZero: localOffset == 0,
            DirIndexHasRoot: hasRootDir,
            DirIndexHasParents: hasParentDirs,
            StoredDir: probeEntry.Dir,
            StoredFileName: probeEntry.FileName);
    }

    public static IEnumerable<string> ListPaths(string pakPath)
    {
        using var reader = new BinaryReader(File.OpenRead(pakPath));

        reader.BaseStream.Seek(-FooterSize, SeekOrigin.End);
        reader.ReadBytes(16); // encryption key guid
        Expect(reader.ReadByte() == 0, "pak index is encrypted");
        Expect(reader.ReadUInt32() == PakMagic, "pak magic not found at expected footer position");
        Expect(reader.ReadInt32() == PakVersion, "unexpected pak version");
        var indexOffset = reader.ReadInt64();
        var indexSize = reader.ReadInt64();

        reader.BaseStream.Position = indexOffset;
        using var index = new BinaryReader(new MemoryStream(reader.ReadBytes(checked((int)indexSize))));
        ReadFString(index); // mount point
        index.ReadInt32(); // entry count
        index.ReadUInt64(); // path hash seed
        Expect(index.ReadInt32() != 0, "pak has no path hash index");
        index.BaseStream.Position += 8 + 8 + 20; // path hash index offset/size/hash
        Expect(index.ReadInt32() != 0, "pak has no full directory index");
        var directoryIndexOffset = index.ReadInt64();
        var directoryIndexSize = index.ReadInt64();

        reader.BaseStream.Position = directoryIndexOffset;
        using var directoryIndex = new BinaryReader(new MemoryStream(reader.ReadBytes(checked((int)directoryIndexSize))));
        var directoryCount = directoryIndex.ReadInt32();
        for (var i = 0; i < directoryCount; i++)
        {
            var dir = ReadFString(directoryIndex);
            var fileCount = directoryIndex.ReadInt32();
            for (var j = 0; j < fileCount; j++)
            {
                var fileName = ReadFString(directoryIndex);
                directoryIndex.ReadInt32(); // entry location
                yield return dir + fileName;
            }
        }
    }

    public static byte[] ExtractEntry(string pakPath, string entryPath, string? oodleDllPath = null)
    {
        oodleDllOverride = oodleDllPath;
        using var reader = new BinaryReader(File.OpenRead(pakPath));

        reader.BaseStream.Seek(-FooterSize, SeekOrigin.End);
        reader.ReadBytes(16); // encryption key guid
        Expect(reader.ReadByte() == 0, "pak index is encrypted");
        Expect(reader.ReadUInt32() == PakMagic, "pak magic not found at expected footer position");
        Expect(reader.ReadInt32() == PakVersion, "unexpected pak version");
        var indexOffset = reader.ReadInt64();
        var indexSize = reader.ReadInt64();
        reader.ReadBytes(20); // index hash
        var compressionMethods = new string[5];
        for (var i = 0; i < compressionMethods.Length; i++)
        {
            compressionMethods[i] = Encoding.ASCII.GetString(reader.ReadBytes(32)).TrimEnd('\0');
        }

        reader.BaseStream.Position = indexOffset;
        using var index = new BinaryReader(new MemoryStream(reader.ReadBytes(checked((int)indexSize))));
        ReadFString(index); // mount point
        index.ReadInt32(); // entry count
        index.ReadUInt64(); // path hash seed
        Expect(index.ReadInt32() != 0, "pak has no path hash index");
        index.BaseStream.Position += 8 + 8 + 20;
        Expect(index.ReadInt32() != 0, "pak has no full directory index");
        var directoryIndexOffset = index.ReadInt64();
        var directoryIndexSize = index.ReadInt64();
        index.BaseStream.Position += 20;
        var encoded = index.ReadBytes(index.ReadInt32());

        var location = -1;
        reader.BaseStream.Position = directoryIndexOffset;
        using var directoryIndex = new BinaryReader(new MemoryStream(reader.ReadBytes(checked((int)directoryIndexSize))));
        var directoryCount = directoryIndex.ReadInt32();
        for (var i = 0; i < directoryCount && location < 0; i++)
        {
            var dir = ReadFString(directoryIndex);
            var fileCount = directoryIndex.ReadInt32();
            for (var j = 0; j < fileCount; j++)
            {
                var fileName = ReadFString(directoryIndex);
                var fileLocation = directoryIndex.ReadInt32();
                if ((dir == "/" ? fileName : dir + fileName) == entryPath)
                {
                    location = fileLocation;
                    break;
                }
            }
        }
        Expect(location >= 0, $"\"{entryPath}\" not found in the pak");

        var entry = DecodeEncodedEntry(encoded, location);

        // The local entry copy in front of the data carries the compression block list.
        reader.BaseStream.Position = entry.Offset;
        reader.BaseStream.Position += 8 + 8 + 8; // offset, size, uncompressed size
        var method = reader.ReadUInt32();
        var storedHash = reader.ReadBytes(20);
        List<(long Start, long End)> blocks = [];
        if (method != 0)
        {
            var blockCount = reader.ReadUInt32();
            for (var i = 0; i < blockCount; i++)
            {
                blocks.Add((reader.ReadInt64(), reader.ReadInt64())); // relative to the entry offset
            }
        }
        Expect(reader.ReadByte() == 0, "entry is encrypted");
        var blockSize = reader.ReadUInt32();

        if (method == 0)
        {
            var data = reader.ReadBytes(checked((int)entry.UncompressedSize));
            Expect(SHA1.HashData(data).SequenceEqual(storedHash), "extracted data hash mismatch");
            return data;
        }

        var methodName = compressionMethods[method - 1];
        var output = new MemoryStream(checked((int)entry.UncompressedSize));
        foreach (var (start, end) in blocks)
        {
            reader.BaseStream.Position = entry.Offset + start;
            var compressed = reader.ReadBytes(checked((int)(end - start)));
            var remaining = entry.UncompressedSize - output.Length;
            var decompressedSize = checked((int)Math.Min(blockSize, remaining));
            output.Write(Decompress(methodName, compressed, decompressedSize));
        }
        Expect(output.Length == entry.UncompressedSize, "decompressed size mismatch");
        return output.ToArray();
    }

    private static byte[] Decompress(string method, byte[] compressed, int uncompressedSize)
    {
        switch (method)
        {
            case "Zlib":
            {
                using var zlib = new System.IO.Compression.ZLibStream(new MemoryStream(compressed), System.IO.Compression.CompressionMode.Decompress);
                var output = new byte[uncompressedSize];
                zlib.ReadExactly(output);
                return output;
            }
            case "Oodle":
                return OodleDecompress(compressed, uncompressedSize);
            default:
                throw new InvalidDataException($"unsupported compression method \"{method}\"");
        }
    }

    // Oodle is proprietary and can't be reimplemented here, so decompression uses
    // the oo2core dll that ships with Unreal Engine (games like Palworld statically
    // link Oodle and carry no copy of their own).
    private static unsafe byte[] OodleDecompress(byte[] compressed, int uncompressedSize)
    {
        if (oodleDecompress == null)
        {
            var dllPath = FindOodleDll()
                ?? throw new FileNotFoundException(
                    "oo2core_*_win64.dll not found. Set \"OodleDll\" in the config, or drop the dll next to the " +
                    "executable. It ships with Unreal Engine (Engine/Binaries/ThirdParty/Oodle/Win64/).");

            var library = System.Runtime.InteropServices.NativeLibrary.Load(dllPath);
            oodleDecompress = (delegate* unmanaged[Cdecl]<byte*, nint, byte*, nint, int, int, int, void*, nint, void*, void*, void*, nint, int, nint>)
                System.Runtime.InteropServices.NativeLibrary.GetExport(library, "OodleLZ_Decompress");
        }

        var output = new byte[uncompressedSize];
        fixed (byte* source = compressed)
        fixed (byte* destination = output)
        {
            var written = oodleDecompress(source, compressed.Length, destination, uncompressedSize, 1, 0, 0, null, 0, null, null, null, 0, 3);
            Expect(written == uncompressedSize, $"Oodle decompression failed ({written} of {uncompressedSize} bytes)");
        }
        return output;
    }

    private static unsafe delegate* unmanaged[Cdecl]<byte*, nint, byte*, nint, int, int, int, void*, nint, void*, void*, void*, nint, int, nint> oodleDecompress;
    private static string? oodleDllOverride;

    // The configured path, else a dll deliberately placed next to the tool. Never
    // searches the user's other installed software.
    private static string? FindOodleDll()
    {
        if (oodleDllOverride != null)
        {
            return File.Exists(oodleDllOverride) ? oodleDllOverride
                : throw new FileNotFoundException($"configured OodleDll not found at \"{oodleDllOverride}\"");
        }
        return Directory.EnumerateFiles(AppContext.BaseDirectory, "oo2core_*_win64.dll").FirstOrDefault();
    }

    public static void WriteModPak(string outputPath, PakFormat format, Dictionary<string, byte[]> entries)
    {
        var output = new MemoryStream();
        using var writer = new BinaryWriter(output);

        // File data (each preceded by the local copy of its entry), and the
        // bit-packed index entries: offset/size 32-bit safe, no compression.
        var encoded = new MemoryStream();
        var encodedWriter = new BinaryWriter(encoded);
        Dictionary<string, int> locations = [];
        foreach (var (path, fileData) in entries)
        {
            var dataOffset = output.Length;
            locations[path] = (int)encoded.Length;
            encodedWriter.Write(0b1110_0000_0000_0000_0000_0000_0000_0000u);
            encodedWriter.Write((uint)dataOffset);
            encodedWriter.Write((uint)fileData.Length);

            writer.Write(format.LocalEntryOffsetIsZero ? 0L : dataOffset);
            writer.Write(fileData.LongLength);
            writer.Write(fileData.LongLength);
            writer.Write(0u); // compression method: none
            writer.Write(SHA1.HashData(fileData));
            writer.Write((byte)0); // flags
            writer.Write(0u); // compression block size
            writer.Write(fileData);
        }

        var pathHashIndex = new MemoryStream();
        var pathHashWriter = new BinaryWriter(pathHashIndex);
        pathHashWriter.Write(entries.Count);
        foreach (var path in entries.Keys)
        {
            pathHashWriter.Write(HashPath((format.HashHasLeadingSlash ? "/" : "") + path, format.PathHashSeed, format.SeedIsAdded));
            pathHashWriter.Write(locations[path]);
        }

        SortedDictionary<string, List<string>> directories = new(StringComparer.Ordinal);
        foreach (var path in entries.Keys)
        {
            var split = path.LastIndexOf('/') + 1;
            var dir = path[..split];
            (directories.TryGetValue(dir, out var files) ? files : directories[dir] = []).Add(path[split..]);
            if (format.DirIndexHasParents)
            {
                for (var slash = dir.IndexOf('/'); slash >= 0 && slash < dir.Length - 1; slash = dir.IndexOf('/', slash + 1))
                {
                    directories.TryAdd(dir[..(slash + 1)], []);
                }
            }
        }
        if (format.DirIndexHasRoot)
        {
            directories.TryAdd("/", []);
        }

        var directoryIndex = new MemoryStream();
        var directoryWriter = new BinaryWriter(directoryIndex);
        directoryWriter.Write(directories.Count);
        foreach (var (dir, files) in directories)
        {
            WriteFString(directoryWriter, dir);
            directoryWriter.Write(files.Count);
            foreach (var file in files)
            {
                WriteFString(directoryWriter, file);
                directoryWriter.Write(locations[dir + file]);
            }
        }

        var pathHashIndexOffset = output.Length;
        writer.Write(pathHashIndex.ToArray());
        var directoryIndexOffset = output.Length;
        writer.Write(directoryIndex.ToArray());

        var primaryIndex = new MemoryStream();
        var indexWriter = new BinaryWriter(primaryIndex);
        WriteFString(indexWriter, format.MountPoint);
        indexWriter.Write(entries.Count);
        indexWriter.Write(format.PathHashSeed);
        indexWriter.Write(1); // has path hash index
        indexWriter.Write(pathHashIndexOffset);
        indexWriter.Write(pathHashIndex.Length);
        indexWriter.Write(SHA1.HashData(pathHashIndex.ToArray()));
        indexWriter.Write(1); // has full directory index
        indexWriter.Write(directoryIndexOffset);
        indexWriter.Write(directoryIndex.Length);
        indexWriter.Write(SHA1.HashData(directoryIndex.ToArray()));
        indexWriter.Write((int)encoded.Length);
        indexWriter.Write(encoded.ToArray());
        indexWriter.Write(0); // non-encoded entries

        var indexOffset = output.Length;
        writer.Write(primaryIndex.ToArray());

        writer.Write(new byte[16]); // encryption key guid
        writer.Write((byte)0); // encrypted index
        writer.Write(PakMagic);
        writer.Write(PakVersion);
        writer.Write(indexOffset);
        writer.Write(primaryIndex.Length);
        writer.Write(SHA1.HashData(primaryIndex.ToArray()));
        writer.Write(new byte[5 * 32]); // compression method names, none used

        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        File.WriteAllBytes(outputPath, output.ToArray());
    }

    private static DecodedEntry DecodeEncodedEntry(byte[] encoded, int position)
    {
        using var reader = new BinaryReader(new MemoryStream(encoded));
        reader.BaseStream.Position = position;
        var flags = reader.ReadUInt32();
        var compressionMethod = (flags >> 23) & 0x3F;
        var offset = (flags & (1u << 31)) != 0 ? reader.ReadUInt32() : reader.ReadInt64();
        var uncompressedSize = (flags & (1u << 30)) != 0 ? reader.ReadUInt32() : reader.ReadInt64();
        var size = compressionMethod != 0
            ? (flags & (1u << 29)) != 0 ? reader.ReadUInt32() : reader.ReadInt64()
            : uncompressedSize;
        return new(offset, uncompressedSize, size, compressionMethod);
    }

    private static ulong HashPath(string path, ulong seed, bool seedIsAdded)
    {
        var bytes = Encoding.Unicode.GetBytes(path.ToLowerInvariant());
        var hash = seedIsAdded ? 0xcbf29ce484222325 + seed : 0xcbf29ce484222325 ^ seed;
        foreach (var b in bytes)
        {
            hash ^= b;
            hash *= 0x00000100000001B3;
        }
        return hash;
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
        writer.Write(value.Length + 1);
        writer.Write(Encoding.ASCII.GetBytes(value));
        writer.Write((byte)0);
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }
}
