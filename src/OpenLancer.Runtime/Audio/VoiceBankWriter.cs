using System;
using System.Collections.Generic;
using System.IO;
using LibreLancer;
using LibreLancer.ContentEdit;
using LibreLancer.Utf;
using OpenLancer.Data.Audio;

namespace OpenLancer.Runtime.Audio;

/// <summary>
/// Writes and reads the flat voice banks of a mod in memory (<see cref="VoiceBankFormat"/>). The root of a flat bank
/// has one leaf for each line. The engine UTF writer makes the bytes, so the bank has the retail header. The edit
/// session holds the bytes until the save, so a plan can read a bank, add, replace or remove a leaf, and write it.
/// The voice plans take it as their bank codec (see <see cref="IVoiceBankCodec"/>).
/// </summary>
public sealed class VoiceBankWriter : IVoiceBankCodec
{
    private VoiceBankWriter()
    {
    }

    /// <summary>The codec of the engine UTF writer.</summary>
    public static VoiceBankWriter Instance { get; } = new();

    /// <summary>
    /// The bytes of a flat bank with these leaves, in this order. Null with the reason when the list is empty, when
    /// a name is not printable ASCII, when a <c>0x</c> name does not parse, or when two leaves give one line hash.
    /// The engine stops loading a bank with two leaves for one line.
    /// </summary>
    public byte[]? Write(IReadOnlyList<VoiceBankLeaf> leaves, out string? reason)
    {
        if (leaves.Count == 0)
        {
            reason = "A voice bank needs at least one line.";
            return null;
        }
        var utf = new EditableUtf();
        var hashes = new HashSet<uint>();
        foreach (var leaf in leaves)
        {
            reason = NameProblem(leaf.Name, hashes);
            if (reason != null)
                return null;
            utf.Root.Children!.Add(new LUtfNode { Name = leaf.Name, Parent = utf.Root, Data = leaf.Wav });
        }
        using var stream = new MemoryStream();
        var result = utf.Save(stream);
        if (result.IsError)
        {
            reason = result.AllMessages();
            return null;
        }
        reason = null;
        return stream.ToArray();
    }

    /// <summary>
    /// The leaves of a flat bank, in file order. Null with the reason when the bank does not pass the rules of
    /// <see cref="VoiceBankFormat.ReadLeafNames"/>, or when the data of a leaf is outside the bank.
    /// </summary>
    public IReadOnlyList<VoiceBankLeaf>? Read(byte[] bank, out string? reason)
    {
        using (var check = new MemoryStream(bank, false))
        {
            if (VoiceBankFormat.ReadLeafNames(check, out reason) == null)
                return null;
        }
        IntermediateNode root;
        try
        {
            root = BankFile.Parse(bank);
        }
        catch (FileException e)
        {
            reason = e.Message;
            return null;
        }
        var leaves = new List<VoiceBankLeaf>(root.Children.Count);
        foreach (var node in root.Children)
        {
            try
            {
                leaves.Add(new VoiceBankLeaf(node.Name, ((LeafNode)node).DataSegment.ToArray()));
            }
            catch (ArgumentException)
            {
                reason = $"The data of the line \"{node.Name}\" is outside the bank. The game does not play the line.";
                return null;
            }
        }
        return leaves;
    }

    private static string? NameProblem(string name, HashSet<uint> hashes)
    {
        if (name.Length == 0 || name.AsSpan().ContainsAnyExceptInRange('!', '~'))
            return $"The leaf name \"{name}\" must have only printable ASCII letters, digits and marks.";
        var hash = VoiceBankFormat.LeafHash(name);
        if (hash == null)
            return $"The hex digits of the leaf name \"{name}\" do not parse.";
        return hashes.Add(hash.Value) ? null : $"The bank already has a leaf for the line hash 0x{hash.Value:X}.";
    }

    /// <summary>Gives the engine UTF parser a bank in memory. <see cref="EditableUtf"/> opens only a file name, and the
    /// engine voice reader keeps only the line hashes.</summary>
    private sealed class BankFile : UtfFile
    {
        public static IntermediateNode Parse(byte[] bank) => parseFile("voice bank", new MemoryStream(bank, false));
    }
}
