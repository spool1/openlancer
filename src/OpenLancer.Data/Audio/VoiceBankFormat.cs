using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using LibreLancer.Data;

namespace OpenLancer.Data.Audio;

/// <summary>
/// The file format of a voice bank, <c>DATA\AUDIO\&lt;voice&gt;.utf</c>. A bank is a UTF file whose root has one leaf
/// for each line of the voice, and each leaf holds the WAV bytes of its line. This class only reads. The bank writer is
/// in the runtime, because it uses the engine.
/// <para>Retail facts: the leaf name of a line is <c>0x</c> and the FLHash of the line name in uppercase hex. The
/// retail UTF reader reads a header of 0x38 bytes. It refuses the file unless the signature is <c>UTF </c>, the
/// version is 0x101 and the node entry size is 0x0C or 0x2C. The OpenLancer engine also plays a leaf whose name is
/// the plain line name.</para>
/// </summary>
public static class VoiceBankFormat
{
    /// <summary>The size of the UTF header in bytes.</summary>
    public const int HeaderSize = 0x38;

    /// <summary>The UTF version that the game reads.</summary>
    public const int Version = 0x101;

    /// <summary>The node entry size of a bank that the OpenLancer engine reads.</summary>
    public const int EntrySize = 0x2C;

    /// <summary>The other node entry size that the retail reader accepts.</summary>
    private const int ShortEntrySize = 0x0C;

    /// <summary>The bytes of a node entry that the OpenLancer engine reads for each node: the next node, the name, the
    /// flags, a pad, the first child or the data offset, and two sizes. A node must have them all in the node
    /// block.</summary>
    private const int EngineEntrySize = 28;

    private const int IntermediateFlag = 0x10;

    /// <summary>The place in a leaf node entry of the offset of its bytes in the data block.</summary>
    private const int LeafDataAt = 16;

    /// <summary>The place in a leaf node entry of the size of its bytes.</summary>
    private const int LeafSizeAt = 24;

    /// <summary>The path of the bank of a voice, <c>DATA\AUDIO\&lt;nickname&gt;.utf</c>. The games look for a bank
    /// only there. The path is not in normal form, and a nickname can make a path that is not valid.</summary>
    public static string BankPath(string nickname) => $@"DATA\AUDIO\{nickname}.utf";

    /// <summary>The name of the bank leaf that holds a line, as the retail banks name it.</summary>
    public static string LeafName(string line) => LeafName(FLHash.CreateID(line));

    /// <summary>The leaf name of a line hash: <c>0x</c> and the hash in uppercase hex, without leading zeros.</summary>
    internal static string LeafName(uint hash) => "0x" + hash.ToString("X", CultureInfo.InvariantCulture);

    /// <summary>
    /// The line hash of a leaf name. A name in the <c>0x</c> form gives its hex value. Another name is a plain line
    /// name and gives its FLHash. Null when the hex digits of a <c>0x</c> name do not parse.
    /// </summary>
    public static uint? LeafHash(string leafName)
    {
        if (!leafName.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return FLHash.CreateID(leafName);
        return uint.TryParse(leafName.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture,
            out var hash)
            ? hash
            : null;
    }

    /// <summary>The reason why the game refuses a bank with this header, or null when the header passes.</summary>
    public static string? HeaderProblem(ReadOnlySpan<byte> header)
    {
        if (header.Length < HeaderSize)
            return $"The bank has {header.Length} bytes, and a UTF header has {HeaderSize}. The game does not read the bank.";
        if (!header[..4].SequenceEqual("UTF "u8))
            return "The bank does not start with the UTF signature. The game does not read the bank.";
        var version = BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
        if (version != Version)
            return $"The bank has the UTF version 0x{version:X}. The game reads only the version 0x{Version:X}.";
        var entrySize = BinaryPrimitives.ReadInt32LittleEndian(header[20..]);
        if (entrySize != EntrySize && entrySize != ShortEntrySize)
            return $"The bank has the node entry size 0x{entrySize:X}. The game reads only 0x{ShortEntrySize:X} or 0x{EntrySize:X}.";
        return null;
    }

    /// <summary>
    /// The leaf names of a flat bank, in file order. The method reads only the header, the node block and the string
    /// block of the stream, never the data block. Null with the reason when the bank does not pass the header rules,
    /// when a block is outside the stream, when a node entry is not complete in the node block, or when the root holds a
    /// folder node. The editor also refuses a bank with node entries of 0x0C bytes.
    /// </summary>
    public static IReadOnlyList<string>? ReadLeafNames(Stream stream, out string? reason) =>
        ReadNodes(stream, out _, out _, out reason)?.ConvertAll(n => n.Name);

    /// <summary>
    /// The leaves of a flat bank with their bytes, in file order. Null with the reason in the cases of
    /// <see cref="ReadLeafNames"/>, and when the bytes of a leaf are outside the file.
    /// </summary>
    public static IReadOnlyList<VoiceBankLeaf>? ReadLeaves(Stream stream, out string? reason)
    {
        if (ReadNodes(stream, out var header, out var nodes, out reason) is not { } found)
            return null;
        long data = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(36));
        var leaves = new List<VoiceBankLeaf>(found.Count);
        foreach (var (name, node) in found)
        {
            long start = node + LeafSizeAt + 4 <= nodes.Length ? data + Int(nodes, node + LeafDataAt) : -1;
            long size = start >= 0 ? Int(nodes, node + LeafSizeAt) : -1;
            if (start < 0 || size < 0 || start + size > stream.Length)
            {
                reason = $"The audio of the leaf {name} is outside the file. The game does not read the bank.";
                return null;
            }
            var bytes = new byte[size];
            stream.Position = start;
            stream.ReadExactly(bytes);
            leaves.Add(new VoiceBankLeaf(name, bytes));
        }
        return leaves;
    }

    /// <summary>The leaf names of a flat bank and the offset of each leaf in the node block, with the header and the
    /// node block. Null with the reason as <see cref="ReadLeafNames"/>.</summary>
    private static List<(string Name, int Node)>? ReadNodes(Stream stream, out byte[] header, out byte[] nodes,
        out string? reason)
    {
        header = new byte[HeaderSize];
        nodes = [];
        var length = stream.Length;
        stream.Position = 0;
        var got = stream.ReadAtLeast(header, HeaderSize, throwOnEndOfStream: false);
        reason = HeaderProblem(header.AsSpan(0, got));
        if (reason != null)
            return null;
        if (BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(20)) != EntrySize)
        {
            reason = $"The bank has node entries of 0x{ShortEntrySize:X} bytes. The editor reads only banks with node entries of 0x{EntrySize:X} bytes.";
            return null;
        }
        long data = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(36));
        if (data < 0 || data > length)
        {
            reason = "The data block of the bank is outside the file. The game does not read the bank.";
            return null;
        }
        var nodeBlock = Block(stream, length, header, 8, 12, "node", out reason);
        var strings = nodeBlock == null ? null : Block(stream, length, header, 24, 32, "string", out reason);
        if (nodeBlock == null || strings == null)
            return null;
        nodes = nodeBlock;
        return Leaves(nodeBlock, strings, out reason);
    }

    /// <summary>The bytes of the block whose offset and size are at these header offsets.</summary>
    private static byte[]? Block(Stream stream, long length, byte[] header, int offsetAt, int sizeAt, string name,
        out string? reason)
    {
        long offset = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(offsetAt));
        long size = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(sizeAt));
        if (offset < 0 || size < 0 || offset + size > length)
        {
            reason = $"The {name} block of the bank is outside the file. The game does not read the bank.";
            return null;
        }
        var block = new byte[size];
        stream.Position = offset;
        stream.ReadExactly(block);
        reason = null;
        return block;
    }

    /// <summary>The names and the node offsets of the children of the root node at the start of the node block.</summary>
    private static List<(string Name, int Node)>? Leaves(byte[] nodes, byte[] strings, out string? reason)
    {
        var names = new List<(string Name, int Node)>();
        reason = "The node block of the bank is broken. The game does not read the bank.";
        if (nodes.Length < EngineEntrySize || (Int(nodes, 8) & IntermediateFlag) == 0)
            return null;
        var next = Int(nodes, 16);
        while (next > 0)
        {
            if (next > nodes.Length - EngineEntrySize || names.Count > nodes.Length / EngineEntrySize)
                return null;
            var name = Name(strings, Int(nodes, next + 4));
            if (name == null)
                return null;
            if ((Int(nodes, next + 8) & IntermediateFlag) != 0)
            {
                reason = $"The bank holds the folder node \"{name}\". A voice bank holds only lines.";
                return null;
            }
            names.Add((name, next));
            next = Int(nodes, next);
        }
        reason = null;
        return names;
    }

    private static int Int(byte[] block, int offset) => BinaryPrimitives.ReadInt32LittleEndian(block.AsSpan(offset));

    private static string? Name(byte[] strings, int offset)
    {
        if (offset < 0 || offset >= strings.Length)
            return null;
        var end = Array.IndexOf(strings, (byte)0, offset);
        return end < 0 ? null : Encoding.ASCII.GetString(strings, offset, end - offset);
    }
}
