using System.Buffers.Binary;
using System.Text;
using ZstdSharp;

namespace RyzonRCC.World;

/// <summary>Reads the chunked binary format used by Roblox .rbxl/.rbxm files.</summary>
internal static class BinaryPlaceReader
{
    const int MaxChunkLength = 256 * 1024 * 1024;
    static readonly byte[] Magic = Encoding.ASCII.GetBytes("<roblox!");

    sealed class ClassBlock(string name, long[] referents)
    {
        public string Name { get; } = name;
        public long[] Referents { get; } = referents;
    }

    public static List<WorldInstance> Load(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        if (file.Length < 32 || !file.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("Not a binary Roblox place file.");

        var classes = new Dictionary<uint, ClassBlock>();
        var instances = new Dictionary<long, WorldInstance>();
        var parents = new Dictionary<long, long>();
        int position = 32;

        while (position < file.Length)
        {
            if (file.Length - position < 16)
                throw new InvalidDataException($"Truncated Roblox chunk header at byte {position}.");

            var chunkName = Encoding.ASCII.GetString(file, position, 4);
            uint compressedLength = ReadU32(file, position + 4);
            uint uncompressedLength = ReadU32(file, position + 8);
            position += 16;
            if (compressedLength > MaxChunkLength || uncompressedLength > MaxChunkLength)
                throw new InvalidDataException($"Roblox chunk {chunkName} exceeds the supported size limit.");

            int storedLength = checked((int)(compressedLength == 0 ? uncompressedLength : compressedLength));
            if (storedLength > file.Length - position)
                throw new InvalidDataException($"Truncated Roblox chunk {chunkName}.");

            ReadOnlySpan<byte> stored = file.AsSpan(position, storedLength);
            position += storedLength;
            byte[] body;
            if (compressedLength == 0)
                body = stored.ToArray();
            else if (stored.Length >= 4 && stored[0] == 0x28 && stored[1] == 0xb5 && stored[2] == 0x2f && stored[3] == 0xfd)
                body = new Decompressor().Unwrap(stored.ToArray()).ToArray();
            else
                body = DecompressLz4Block(stored, checked((int)uncompressedLength));

            if (body.Length != uncompressedLength)
                throw new InvalidDataException($"Roblox chunk {chunkName} decoded to {body.Length} bytes, expected {uncompressedLength}.");

            switch (chunkName)
            {
                case "INST":
                    ReadInstances(body, classes, instances);
                    break;
                case "PROP":
                    ReadProperties(body, classes, instances);
                    break;
                case "PRNT":
                    ReadParents(body, parents);
                    break;
                case "END\0":
                    position = file.Length;
                    break;
            }
        }

        var childrenByParent = new Dictionary<long, List<long>>();
        foreach (var (child, parent) in parents)
        {
            if (!instances.ContainsKey(child))
                continue;
            if (!childrenByParent.TryGetValue(parent, out var children))
                childrenByParent[parent] = children = new List<long>();
            children.Add(child);
        }

        var dataModelRoots = parents.Where(pair => pair.Value == -1 && instances.TryGetValue(pair.Key, out var inst) && inst.ClassName == "DataModel")
            .Select(pair => pair.Key)
            .ToHashSet();
        IEnumerable<long> rootRefs = parents
            .Where(pair => pair.Value == -1 && !dataModelRoots.Contains(pair.Key))
            .Select(pair => pair.Key);
        var result = new List<WorldInstance>();
        var visited = new HashSet<long>();

        void Attach(long referent, WorldInstance node)
        {
            if (!visited.Add(referent))
                throw new InvalidDataException($"Roblox place contains a parent cycle at referent {referent}.");
            if (!childrenByParent.TryGetValue(referent, out var children))
                return;
            foreach (long childRef in children)
            {
                if (!instances.TryGetValue(childRef, out var child))
                    continue;
                node.Children.Add(child);
                Attach(childRef, child);
            }
        }

        foreach (long rootRef in dataModelRoots)
        {
            if (childrenByParent.TryGetValue(rootRef, out var serviceRefs))
            {
                foreach (long serviceRef in serviceRefs)
                {
                    if (!instances.TryGetValue(serviceRef, out var service))
                        continue;
                    result.Add(service);
                    Attach(serviceRef, service);
                    visited.Add(rootRef);
                }
            }
        }

        foreach (long rootRef in rootRefs)
        {
            if (!instances.TryGetValue(rootRef, out var root))
                continue;
            result.Add(root);
            Attach(rootRef, root);
        }

        foreach (var (referent, instance) in instances)
            if (!visited.Contains(referent) && !parents.ContainsKey(referent))
                result.Add(instance);

        return result;
    }

    static void ReadInstances(byte[] body, Dictionary<uint, ClassBlock> classes, Dictionary<long, WorldInstance> instances)
    {
        var r = new ChunkReader(body);
        uint classId = r.ReadU32();
        string className = r.ReadString();
        r.ReadByte(); // isService
        int count = r.ReadCount();
        long[] referents = r.ReadReferents(count);
        classes[classId] = new ClassBlock(className, referents);
        foreach (long referent in referents)
        {
            if (!instances.TryAdd(referent, new WorldInstance
                {
                    ClassName = className,
                    Referent = referent.ToString(System.Globalization.CultureInfo.InvariantCulture)
                }))
                throw new InvalidDataException($"Duplicate Roblox referent {referent}.");
        }
        r.EnsureConsumed();
    }

    static void ReadProperties(byte[] body, Dictionary<uint, ClassBlock> classes, Dictionary<long, WorldInstance> instances)
    {
        var r = new ChunkReader(body);
        uint classId = r.ReadU32();
        string propertyName = r.ReadString();
        byte type = r.ReadByte();
        if (!classes.TryGetValue(classId, out var block))
            throw new InvalidDataException($"Property {propertyName} references unknown class id {classId}.");

        int count = block.Referents.Length;
        switch (type)
        {
            case 0x01: // String / ProtectedString
            case 0x1d: // Bytecode
            {
                for (int i = 0; i < count; i++)
                {
                    byte[] value = r.ReadLengthPrefixedBytes();
                    if (type == 0x01 && instances.TryGetValue(block.Referents[i], out var inst))
                        inst.Props[propertyName] = Encoding.UTF8.GetString(value);
                    else if (type == 0x1d)
                        Log.Warn($"BinaryPlaceReader: compiled bytecode property '{propertyName}' on {block.Name} cannot be recompiled for this client version.");
                }
                break;
            }
            case 0x02:
            {
                for (int i = 0; i < count; i++)
                    Set(block.Referents[i], propertyName, r.ReadByte() != 0, instances);
                break;
            }
            case 0x03:
            {
                int[] values = r.ReadZigZagInt32s(count);
                for (int i = 0; i < count; i++)
                    Set(block.Referents[i], propertyName, values[i], instances);
                break;
            }
            case 0x04:
            {
                float[] values = r.ReadFloat32s(count);
                for (int i = 0; i < count; i++)
                    Set(block.Referents[i], propertyName, values[i], instances);
                break;
            }
            case 0x05:
            {
                double[] values = r.ReadFloat64s(count);
                for (int i = 0; i < count; i++)
                    Set(block.Referents[i], propertyName, values[i], instances);
                break;
            }
            case 0x06: // UDim
            {
                float[] scales = r.ReadFloat32s(count);
                int[] offsets = r.ReadZigZagInt32s(count);
                for (int i = 0; i < count; i++)
                    Set(block.Referents[i], propertyName, new UDimVal(scales[i], offsets[i]), instances);
                break;
            }
            case 0x07: // UDim2
            {
                float[] xs = r.ReadFloat32s(count);
                float[] ys = r.ReadFloat32s(count);
                int[] xo = r.ReadZigZagInt32s(count);
                int[] yo = r.ReadZigZagInt32s(count);
                for (int i = 0; i < count; i++)
                    Set(block.Referents[i], propertyName, new UDim2Val(xs[i], xo[i], ys[i], yo[i]), instances);
                break;
            }
            case 0x0c:
            {
                float[] red = r.ReadFloat32s(count);
                float[] green = r.ReadFloat32s(count);
                float[] blue = r.ReadFloat32s(count);
                for (int i = 0; i < count; i++)
                    Set(block.Referents[i], propertyName, new Color3Val(red[i], green[i], blue[i]), instances);
                break;
            }
            case 0x0d:
            {
                float[] x = r.ReadFloat32s(count);
                float[] y = r.ReadFloat32s(count);
                for (int i = 0; i < count; i++)
                    Set(block.Referents[i], propertyName, new Vec2Val(x[i], y[i]), instances);
                break;
            }
            case 0x0e:
            {
                float[] x = r.ReadFloat32s(count);
                float[] y = r.ReadFloat32s(count);
                float[] z = r.ReadFloat32s(count);
                for (int i = 0; i < count; i++)
                    Set(block.Referents[i], propertyName, new Vec3Val(x[i], y[i], z[i]), instances);
                break;
            }
            case 0x10:
                ReadCFrames(ref r, block.Referents, propertyName, instances);
                break;
            case 0x0b:   // BrickColor
            case 0x12:   // Enum
            {
                ReadOnlySpan<byte> bytes = r.ReadBytes(checked(count * 4));
                for (int i = 0; i < count; i++)
                    Set(block.Referents[i], propertyName, bytes[i] << 24 | bytes[count + i] << 16 | bytes[count * 2 + i] << 8 | bytes[count * 3 + i], instances);
                break;
            }
            case 0x13:
            {
                long[] refs = r.ReadReferents(count);
                for (int i = 0; i < count; i++)
                    Set(block.Referents[i], propertyName, new PendingRef(refs[i].ToString(System.Globalization.CultureInfo.InvariantCulture)), instances);
                break;
            }
            case 0x1a:
            {
                byte[] red = r.ReadBytes(count).ToArray();
                byte[] green = r.ReadBytes(count).ToArray();
                byte[] blue = r.ReadBytes(count).ToArray();
                for (int i = 0; i < count; i++)
                    Set(block.Referents[i], propertyName, new Color3u8Val(red[i], green[i], blue[i]), instances);
                break;
            }
            case 0x1b:
            {
                long[] values = r.ReadZigZagInt64s(count);
                for (int i = 0; i < count; i++)
                    Set(block.Referents[i], propertyName, values[i], instances);
                break;
            }
            default:
                return;   // a type this server does not use: each property has its own chunk, so it can be left unread
        }
        try { r.EnsureConsumed(); }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException($"Malformed Roblox property '{propertyName}' (type {type}, class {block.Name}): {ex.Message}", ex);
        }
    }

    static float Raw(ref ChunkReader r) => System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(r.ReadBytes(4));

    static void ReadCFrames(ref ChunkReader r, long[] referents, string propertyName, Dictionary<long, WorldInstance> instances)
    {
        int count = referents.Length;
        var rotations = new CFrameVal[count];
        for (int i = 0; i < count; i++)
        {
            byte id = r.ReadByte();
            rotations[i] = id switch
            {
                0x02 => new CFrameVal(0, 0, 0),
                0x03 => new CFrameVal(0, 0, 0, 1, 0, 0, 0, 0, 1, 0, -1, 0),
                0x05 => new CFrameVal(0, 0, 0, 1, 0, 0, 0, -1, 0, 0, 0, -1),
                0x06 => new CFrameVal(0, 0, 0, 1, 0, 0, 0, 0, -1, 0, 1, 0),
                0x07 => new CFrameVal(0, 0, 0, 0, 1, 0, 1, 0, 0, 0, 0, -1),
                0x09 => new CFrameVal(0, 0, 0, 0, 1, 0, 0, 0, 1, 1, 0, 0),
                0x0a => new CFrameVal(0, 0, 0, 0, 1, 0, -1, 0, 0, 0, 0, 1),
                0x0c => new CFrameVal(0, 0, 0, 0, 1, 0, 0, 0, -1, -1, 0, 0),
                0x0d => new CFrameVal(0, 0, 0, 0, 0, 1, 1, 0, 0, 0, 1, 0),
                0x0e => new CFrameVal(0, 0, 0, 0, 0, 1, 0, 1, 0, -1, 0, 0),
                0x10 => new CFrameVal(0, 0, 0, 0, 0, 1, -1, 0, 0, 0, -1, 0),
                0x11 => new CFrameVal(0, 0, 0, 0, 0, 1, 0, -1, 0, 1, 0, 0),
                0x14 => new CFrameVal(0, 0, 0, -1, 0, 0, 0, 1, 0, 0, 0, -1),
                0x15 => new CFrameVal(0, 0, 0, -1, 0, 0, 0, 0, 1, 0, 1, 0),
                0x17 => new CFrameVal(0, 0, 0, -1, 0, 0, 0, -1, 0, 0, 0, 1),
                0x18 => new CFrameVal(0, 0, 0, -1, 0, 0, 0, 0, -1, 0, -1, 0),
                0x19 => new CFrameVal(0, 0, 0, 0, -1, 0, 1, 0, 0, 0, 0, 1),
                0x1b => new CFrameVal(0, 0, 0, 0, -1, 0, 0, 0, 1, -1, 0, 0),
                0x1c => new CFrameVal(0, 0, 0, 0, -1, 0, -1, 0, 0, 0, 0, -1),
                0x1e => new CFrameVal(0, 0, 0, 0, -1, 0, 0, 0, -1, 1, 0, 0),
                0x1f => new CFrameVal(0, 0, 0, 0, 0, -1, 1, 0, 0, 0, -1, 0),
                0x20 => new CFrameVal(0, 0, 0, 0, 0, -1, 0, 1, 0, 1, 0, 0),
                0x22 => new CFrameVal(0, 0, 0, 0, 0, -1, -1, 0, 0, 0, 1, 0),
                0x23 => new CFrameVal(0, 0, 0, 0, 0, -1, 0, -1, 0, -1, 0, 0),
                0x00 => new CFrameVal(0, 0, 0, Raw(ref r), Raw(ref r), Raw(ref r), Raw(ref r), Raw(ref r), Raw(ref r), Raw(ref r), Raw(ref r), Raw(ref r)),
                _ => throw new InvalidDataException($"Unsupported compressed CFrame rotation id {id} in property {propertyName}.")
            };
        }

        float[] x = r.ReadFloat32s(count);
        float[] y = r.ReadFloat32s(count);
        float[] z = r.ReadFloat32s(count);
        for (int i = 0; i < count; i++)
        {
            var value = rotations[i] with { X = x[i], Y = y[i], Z = z[i] };
            Set(referents[i], propertyName, value, instances);
        }
    }

    static void ReadParents(byte[] body, Dictionary<long, long> parents)
    {
        var r = new ChunkReader(body);
        byte version = r.ReadByte();
        if (version != 0)
            throw new InvalidDataException($"Unsupported Roblox parent chunk version {version}.");
        int count = r.ReadCount();
        long[] children = r.ReadReferents(count);
        long[] parentRefs = r.ReadReferents(count);
        for (int i = 0; i < count; i++)
            parents[children[i]] = parentRefs[i];
        r.EnsureConsumed();
    }

    static void Set(long referent, string propertyName, object value, Dictionary<long, WorldInstance> instances)
    {
        if (instances.TryGetValue(referent, out var instance))
            instance.Props[propertyName] = value;
    }

    static uint ReadU32(byte[] data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));

    static byte[] DecompressLz4Block(ReadOnlySpan<byte> source, int expectedLength)
    {
        var output = new byte[expectedLength];
        int input = 0, written = 0;
        while (input < source.Length)
        {
            byte token = source[input++];
            int literalLength = token >> 4;
            if (literalLength == 15)
                literalLength = checked(literalLength + ReadLz4Length(source, ref input));
            if (literalLength > source.Length - input || literalLength > output.Length - written)
                throw new InvalidDataException("Invalid LZ4 literal length in Roblox place.");
            source.Slice(input, literalLength).CopyTo(output.AsSpan(written));
            input += literalLength;
            written += literalLength;
            if (input == source.Length)
                break;
            if (source.Length - input < 2)
                throw new InvalidDataException("Truncated LZ4 match offset in Roblox place.");

            int offset = source[input] | (source[input + 1] << 8);
            input += 2;
            if (offset == 0 || offset > written)
                throw new InvalidDataException("Invalid LZ4 match offset in Roblox place.");
            int matchLength = (token & 0x0f) + 4;
            if ((token & 0x0f) == 15)
                matchLength = checked(matchLength + ReadLz4Length(source, ref input));
            if (matchLength > output.Length - written)
                throw new InvalidDataException("Invalid LZ4 match length in Roblox place.");
            for (int i = 0; i < matchLength; i++)
                output[written + i] = output[written - offset + i];
            written += matchLength;
        }
        if (written != expectedLength)
            throw new InvalidDataException($"LZ4 block decoded to {written} bytes, expected {expectedLength}.");
        return output;
    }

    static int ReadLz4Length(ReadOnlySpan<byte> source, ref int position)
    {
        int length = 0;
        byte value;
        do
        {
            if (position >= source.Length)
                throw new InvalidDataException("Truncated LZ4 length in Roblox place.");
            value = source[position++];
            length = checked(length + value);
        } while (value == 255);
        return length;
    }

    ref struct ChunkReader(ReadOnlySpan<byte> data)
    {
        readonly ReadOnlySpan<byte> _data = data;
        int _position;

        public byte ReadByte() => ReadBytes(1)[0];
        public uint ReadU32() => BinaryPrimitives.ReadUInt32LittleEndian(ReadBytes(4));
        public string ReadString() => Encoding.UTF8.GetString(ReadBytes(ReadCount()));
        public byte[] ReadLengthPrefixedBytes() => ReadBytes(ReadCount()).ToArray();

        public int ReadCount()
        {
            uint count = ReadU32();
            if (count > int.MaxValue)
                throw new InvalidDataException("Roblox place chunk contains an oversized count.");
            return (int)count;
        }

        public ReadOnlySpan<byte> ReadBytes(int count)
        {
            if (count < 0 || count > _data.Length - _position)
                throw new InvalidDataException("Truncated Roblox place chunk.");
            var value = _data.Slice(_position, count);
            _position += count;
            return value;
        }

        public float ReadFloat32() => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32BigEndian(ReadBytes(4)));

        public long[] ReadReferents(int count)
        {
            ReadOnlySpan<byte> bytes = ReadBytes(checked(count * 4));
            var result = new long[count];
            long previous = 0;
            for (int i = 0; i < count; i++)
            {
                uint encoded = ReadInterleavedUInt32(bytes, count, i);
                long delta = (long)(encoded >> 1) ^ -(long)(encoded & 1);
                previous = checked(previous + delta);
                result[i] = previous;
            }
            return result;
        }

        public int[] ReadZigZagInt32s(int count)
        {
            ReadOnlySpan<byte> bytes = ReadBytes(checked(count * 4));
            var result = new int[count];
            for (int i = 0; i < count; i++)
            {
                uint encoded = ReadInterleavedUInt32(bytes, count, i);
                result[i] = (int)((encoded >> 1) ^ (uint)-(int)(encoded & 1));
            }
            return result;
        }

        public long[] ReadZigZagInt64s(int count)
        {
            ReadOnlySpan<byte> bytes = ReadBytes(checked(count * 8));
            var result = new long[count];
            for (int i = 0; i < count; i++)
            {
                ulong encoded = ReadInterleavedUInt64(bytes, count, i);
                result[i] = (long)((encoded >> 1) ^ (ulong)-(long)(encoded & 1));
            }
            return result;
        }

        public float[] ReadFloat32s(int count)
        {
            ReadOnlySpan<byte> bytes = ReadBytes(checked(count * 4));
            var result = new float[count];
            // Roblox floats are stored with the sign bit rotated to the lowest bit (so small values compress well)
            for (int i = 0; i < count; i++)
            {
                uint encoded = ReadInterleavedUInt32(bytes, count, i);
                result[i] = BitConverter.Int32BitsToSingle(unchecked((int)((encoded >> 1) | (encoded << 31))));
            }
            return result;
        }

        public double[] ReadFloat64s(int count)
        {
            ReadOnlySpan<byte> bytes = ReadBytes(checked(count * 8));
            var result = new double[count];
            // Float64 is the one numeric type stored plainly: little-endian IEEE 754, not interleaved
            for (int i = 0; i < count; i++)
                result[i] = BinaryPrimitives.ReadDoubleLittleEndian(bytes.Slice(i * 8, 8));
            return result;
        }

        public void SkipPropertyValues(byte type, int count)
        {
            int fixedSize = type switch
            {
                0x06 => 8,
                0x07 => 16,
                0x08 => 24,
                0x09 or 0x0a => 1,
                0x10 => 16,
                0x13 => 6,
                0x16 => 8,
                0x17 => 16,
                0x1b => 16,
                0x1f => 16,
                _ => 0
            };
            if (fixedSize != 0)
            {
                ReadBytes(checked(fixedSize * count));
                return;
            }

            switch (type)
            {
                case 0x14:
                    for (int i = 0; i < count; i++)
                        ReadBytes(checked(ReadByte() * 12));
                    return;
                case 0x15:
                    for (int i = 0; i < count; i++)
                        ReadBytes(checked(ReadByte() * 20));
                    return;
                case 0x18:
                    for (int i = 0; i < count; i++)
                    {
                        if (ReadByte() != 0)
                            ReadBytes(20);
                    }
                    return;
                case 0x1c:
                case 0x1d:
                    for (int i = 0; i < count; i++)
                        ReadBytes(ReadCount());
                    return;
                default:
                    throw new InvalidDataException($"Unsupported Roblox place property type {type}.");
            }
        }

        public void EnsureConsumed()
        {
            if (_position != _data.Length)
                throw new InvalidDataException($"Roblox place chunk has {_data.Length - _position} unparsed bytes.");
        }

        static uint ReadInterleavedUInt32(ReadOnlySpan<byte> data, int count, int index) =>
            BinaryPrimitives.ReadUInt32BigEndian(stackalloc byte[]
            {
                data[index],
                data[count + index],
                data[count * 2 + index],
                data[count * 3 + index]
            });

        static ulong ReadInterleavedUInt64(ReadOnlySpan<byte> data, int count, int index) =>
            BinaryPrimitives.ReadUInt64BigEndian(stackalloc byte[]
            {
                data[index],
                data[count + index],
                data[count * 2 + index],
                data[count * 3 + index],
                data[count * 4 + index],
                data[count * 5 + index],
                data[count * 6 + index],
                data[count * 7 + index]
            });
    }
}
