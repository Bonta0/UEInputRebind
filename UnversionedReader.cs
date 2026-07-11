using System.Text;

namespace UEInputRebind;

// Decodes structs saved with UE's unversioned property serialization (cooked
// packages carry no property tags), driven by the schemas of a .usmap dump and
// the package's name table. Values map to plain .NET objects: structs become
// dictionaries, zero-masked properties become null.
internal class UnversionedReader
{
    private readonly UsmapFile usmap;
    private readonly IReadOnlyList<string> packageNames;
    private readonly BinaryReader reader;

    // Core structs with native serializers write raw values without a header;
    // sizes for UE 5.x (vectors use double components).
    private static readonly Dictionary<string, int> NativeStructSizes = new()
    {
        ["Vector2D"] = 16, ["Vector"] = 24, ["Vector4"] = 32, ["Rotator"] = 24, ["Quat"] = 32,
        ["LinearColor"] = 16, ["Color"] = 4, ["Box2D"] = 33, ["IntPoint"] = 8, ["IntVector"] = 12,
        ["Guid"] = 16, ["DateTime"] = 8, ["Timespan"] = 8, ["FrameNumber"] = 4,
    };

    public UnversionedReader(UsmapFile usmap, IReadOnlyList<string> packageNames, byte[] data)
    {
        this.usmap = usmap;
        this.packageNames = packageNames;
        reader = new(new MemoryStream(data));
    }

    // Reads a cooked DataTable export: the UDataTable object's own properties,
    // then the row map. Verifies the data was consumed exactly to the trailing
    // package tag, which validates every byte of the decode.
    public static List<(string RowName, Dictionary<string, object?> Row)> ReadDataTableRows(
        UsmapFile usmap, IReadOnlyList<string> packageNames, byte[] uexp, string rowStructName)
    {
        var self = new UnversionedReader(usmap, packageNames, uexp);
        self.ReadStruct("DataTable");
        if (self.reader.ReadInt32() != 0)
        {
            self.reader.BaseStream.Position += 16; // optional object guid
        }

        var rowCount = self.reader.ReadInt32();
        List<(string, Dictionary<string, object?>)> rows = [];
        for (var i = 0; i < rowCount; i++)
        {
            var rowName = self.ReadFName();
            rows.Add((rowName, self.ReadStruct(rowStructName)));
        }

        if (self.reader.BaseStream.Position != uexp.Length - 4)
        {
            throw new InvalidDataException($"DataTable rows ended at {self.reader.BaseStream.Position} instead of {uexp.Length - 4}");
        }
        return rows;
    }

    public Dictionary<string, object?> ReadStruct(string structName)
    {
        var result = new Dictionary<string, object?>();
        foreach (var (index, isZero) in ReadHeader())
        {
            var found = usmap.FindProperty(structName, index)
                ?? throw new InvalidDataException($"{structName}: no property at index {index} (position {reader.BaseStream.Position})");
            var name = found.Property.ArrayDim > 1 ? $"{found.Property.Name}[{found.ArrayElement}]" : found.Property.Name;
            result[name] = isZero ? null : ReadValue(found.Property.Type, $"{structName}.{name}");
        }
        return result;
    }

    // An unversioned header is a list of u16 fragments (skip count, zero flag,
    // last flag, value count) followed by a zero mask covering the values of the
    // fragments that flagged zeroes.
    private List<(int Index, bool IsZero)> ReadHeader()
    {
        List<(int Skip, bool HasZeroes, int ValueCount)> fragments = [];
        while (true)
        {
            var packed = reader.ReadUInt16();
            fragments.Add((packed & 0x7F, (packed & 0x80) != 0, packed >> 9));
            if ((packed & 0x100) != 0)
            {
                break;
            }
        }

        var zeroBits = fragments.Where(f => f.HasZeroes).Sum(f => f.ValueCount);
        var zeroMask = Array.Empty<byte>();
        if (zeroBits > 0)
        {
            var maskBytes = zeroBits <= 8 ? 1 : zeroBits <= 16 ? 2 : (zeroBits + 31) / 32 * 4;
            zeroMask = reader.ReadBytes(maskBytes);
        }

        List<(int, bool)> result = [];
        int index = 0, zeroIndex = 0;
        foreach (var fragment in fragments)
        {
            index += fragment.Skip;
            for (var i = 0; i < fragment.ValueCount; i++)
            {
                var isZero = fragment.HasZeroes && (zeroMask[zeroIndex / 8] & 1 << zeroIndex % 8) != 0;
                zeroIndex += fragment.HasZeroes ? 1 : 0;
                result.Add((index++, isZero));
            }
        }
        return result;
    }

    private object? ReadValue(UsmapType type, string context)
    {
        switch (type.Kind)
        {
            case UsmapTypeKind.Bool: return reader.ReadByte() != 0;
            case UsmapTypeKind.Byte: case UsmapTypeKind.Int8: return reader.ReadByte();
            case UsmapTypeKind.Int16: return reader.ReadInt16();
            case UsmapTypeKind.UInt16: return reader.ReadUInt16();
            case UsmapTypeKind.Int: return reader.ReadInt32();
            case UsmapTypeKind.UInt32: return reader.ReadUInt32();
            case UsmapTypeKind.Int64: return reader.ReadInt64();
            case UsmapTypeKind.UInt64: return reader.ReadUInt64();
            case UsmapTypeKind.Float: return reader.ReadSingle();
            case UsmapTypeKind.Double: return reader.ReadDouble();
            case UsmapTypeKind.Name: return ReadFName();
            case UsmapTypeKind.Str: return ReadFString();
            case UsmapTypeKind.Object:
            case UsmapTypeKind.Interface:
            case UsmapTypeKind.WeakObject:
                return reader.ReadInt32(); // package index
            case UsmapTypeKind.SoftObject:
                return $"{ReadFName()}.{ReadFName()}{ReadFString()}"; // top level asset path + sub path
            case UsmapTypeKind.Text: return ReadFText(context);
            case UsmapTypeKind.Enum: return ReadValue(type.Inner!, context);
            case UsmapTypeKind.Struct:
                if (NativeStructSizes.TryGetValue(type.StructName!, out var size))
                {
                    reader.BaseStream.Position += size;
                    return type.StructName;
                }
                return ReadStruct(type.StructName!);
            case UsmapTypeKind.Array:
            case UsmapTypeKind.Set:
            {
                var count = reader.ReadInt32();
                List<object?> items = [];
                for (var i = 0; i < count; i++)
                {
                    items.Add(ReadValue(type.Inner!, context + "[]"));
                }
                return items;
            }
            case UsmapTypeKind.Map:
            {
                reader.ReadInt32(); // keys to remove
                var count = reader.ReadInt32();
                List<(object? Key, object? Value)> entries = [];
                for (var i = 0; i < count; i++)
                {
                    entries.Add((ReadValue(type.Inner!, context + ".key"), ReadValue(type.Value!, context + ".value")));
                }
                return entries;
            }
            default:
                throw new InvalidDataException($"{context}: unsupported property kind {type.Kind} at {reader.BaseStream.Position}");
        }
    }

    private string? ReadFText(string context)
    {
        reader.ReadUInt32(); // flags
        var historyType = reader.ReadSByte();
        switch (historyType)
        {
            case -1: // no history: optional culture invariant string
                return reader.ReadInt32() != 0 ? ReadFString() : null;
            case 0: // base: namespace, key, source
                ReadFString();
                ReadFString();
                return ReadFString();
            case 11: // string table entry
                ReadFName();
                return ReadFString();
            default:
                throw new InvalidDataException($"{context}: unsupported FText history type {historyType}");
        }
    }

    private string ReadFName()
    {
        var index = reader.ReadUInt32();
        var number = reader.ReadInt32();
        var name = packageNames[checked((int)index)];
        return number == 0 ? name : $"{name}_{number - 1}";
    }

    private string ReadFString()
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
}
