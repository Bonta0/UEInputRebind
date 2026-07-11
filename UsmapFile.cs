using System.Text;

namespace UEInputRebind;

// Parser for .usmap reflection dumps (UnrealMappingsDumper / Dumper-7 output):
// the property schemas of every struct and class, needed to decode cooked assets
// saved with unversioned property serialization.
internal class UsmapFile
{
    public required Dictionary<string, UsmapStruct> Structs { get; init; }

    public static UsmapFile Read(string path)
    {
        using var reader = new BinaryReader(new MemoryStream(File.ReadAllBytes(path)));

        if (reader.ReadUInt16() != 0x30C4)
        {
            throw new InvalidDataException("not a .usmap file");
        }
        var version = reader.ReadByte();
        if (version >= 1 && reader.ReadInt32() > 0)
        {
            throw new InvalidDataException("usmap package versioning blocks are not supported");
        }
        var compressionMethod = reader.ReadByte();
        reader.ReadUInt32(); // compressed size
        reader.ReadUInt32(); // decompressed size
        if (compressionMethod != 0)
        {
            throw new InvalidDataException("compressed usmap files are not supported — re-dump without compression");
        }

        var nameCount = reader.ReadInt32();
        var names = new string[nameCount];
        for (var i = 0; i < nameCount; i++)
        {
            int length = version >= 2 ? reader.ReadUInt16() : reader.ReadByte();
            names[i] = Encoding.UTF8.GetString(reader.ReadBytes(length));
        }

        // Enum values are only skipped, not used. Version 4 (UnrealMappingsDumper)
        // stores an explicit 64-bit value per entry; older versions just entry names.
        var enumCount = reader.ReadInt32();
        for (var i = 0; i < enumCount; i++)
        {
            reader.ReadUInt32(); // enum name
            int entryCount = version >= 3 ? reader.ReadUInt16() : reader.ReadByte();
            reader.BaseStream.Position += entryCount * (version >= 4 ? 12L : 4L);
        }

        var structCount = reader.ReadInt32();
        var structs = new Dictionary<string, UsmapStruct>(structCount);
        for (var i = 0; i < structCount; i++)
        {
            var name = names[reader.ReadUInt32()];
            var super = reader.ReadUInt32();
            var propertyCount = reader.ReadUInt16();
            var serializedCount = reader.ReadUInt16();
            var properties = new List<UsmapProperty>(serializedCount);
            for (var j = 0; j < serializedCount; j++)
            {
                var index = reader.ReadUInt16();
                var arrayDim = reader.ReadByte();
                var propertyName = names[reader.ReadUInt32()];
                properties.Add(new(index, arrayDim, propertyName, ReadType(reader, names)));
            }
            structs[name] = new()
            {
                Name = name,
                Super = super == uint.MaxValue ? null : names[super],
                PropertyCount = propertyCount,
                Properties = properties,
            };
        }

        return new() { Structs = structs };
    }

    // Total flattened property index count including the super chain; unversioned
    // headers index into this flattened space (super properties first).
    public int FlattenedCount(string? structName)
    {
        return structName != null && Structs.TryGetValue(structName, out var found)
            ? FlattenedCount(found.Super) + found.PropertyCount
            : 0;
    }

    public (UsmapProperty Property, int ArrayElement)? FindProperty(string structName, int flattenedIndex)
    {
        var current = Structs[structName];
        var superCount = FlattenedCount(current.Super);
        if (flattenedIndex < superCount)
        {
            return FindProperty(current.Super!, flattenedIndex);
        }
        var local = flattenedIndex - superCount;
        foreach (var property in current.Properties)
        {
            if (local >= property.Index && local < property.Index + property.ArrayDim)
            {
                return (property, local - property.Index);
            }
        }
        return null;
    }

    private static UsmapType ReadType(BinaryReader reader, string[] names)
    {
        var kind = (UsmapTypeKind)reader.ReadByte();
        switch (kind)
        {
            case UsmapTypeKind.Array:
            case UsmapTypeKind.Set:
            case UsmapTypeKind.Optional:
                return new() { Kind = kind, Inner = ReadType(reader, names) };
            case UsmapTypeKind.Struct:
                return new() { Kind = kind, StructName = names[reader.ReadUInt32()] };
            case UsmapTypeKind.Map:
            {
                var key = ReadType(reader, names);
                var value = ReadType(reader, names);
                return new() { Kind = kind, Inner = key, Value = value };
            }
            case UsmapTypeKind.Enum:
            {
                var inner = ReadType(reader, names);
                return new() { Kind = kind, Inner = inner, StructName = names[reader.ReadUInt32()] };
            }
            default:
                return new() { Kind = kind };
        }
    }
}

internal class UsmapStruct
{
    public required string Name { get; init; }
    public required string? Super { get; init; }
    public required int PropertyCount { get; init; }
    public required List<UsmapProperty> Properties { get; init; }
}

internal record UsmapProperty(int Index, int ArrayDim, string Name, UsmapType Type);

internal class UsmapType
{
    public required UsmapTypeKind Kind { get; init; }
    public UsmapType? Inner { get; init; }   // array/set/optional element, map key, enum underlying type
    public UsmapType? Value { get; init; }   // map value
    public string? StructName { get; init; } // struct or enum name
}

internal enum UsmapTypeKind : byte
{
    Byte, Bool, Int, Float, Object, Name, Delegate, Double, Array, Struct, Str, Text,
    Interface, MulticastDelegate, WeakObject, LazyObject, AssetObject, SoftObject,
    UInt64, UInt32, UInt16, Int64, Int16, Int8, Map, Set, Enum, FieldPath, Optional,
}
