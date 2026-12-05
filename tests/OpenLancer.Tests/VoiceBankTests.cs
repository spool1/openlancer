using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreLancer.ContentEdit;
using LibreLancer.Data;
using LibreLancer.Media;
using LibreLancer.Utf.Audio;
using OpenLancer.Data.Audio;
using OpenLancer.Runtime.Audio;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The voice bank format and the bank writer: the retail header rules, the leaf names, and a bank that the engine
/// voice reader and the bank reader read back with the same lines.
/// </summary>
public sealed class VoiceBankTests
{
    private static readonly string[] Lines = ["ol_test_line_01", "ol_test_line_02", "ol_test_line_03"];

    /// <summary>A mono 16-bit PCM WAV file of this many samples.</summary>
    private static byte[] Wav(int samples)
    {
        var pcm = new byte[samples * 2];
        for (var i = 0; i < pcm.Length; i++)
            pcm[i] = (byte)(i * 7 + samples);
        using var stream = new MemoryStream();
        AudioImporter.WritePcmWav(LdFormat.Mono16, 22050, pcm, stream);
        return stream.ToArray();
    }

    private static List<VoiceBankLeaf> ThreeLeaves() =>
        Lines.Select((line, i) => new VoiceBankLeaf(VoiceBankFormat.LeafName(line), Wav(10 + i * 5))).ToList();

    private static byte[] Bank(IReadOnlyList<VoiceBankLeaf> leaves)
    {
        var bytes = VoiceBankWriter.Instance.Write(leaves, out var reason);
        Assert.Null(reason);
        return Assert.IsType<byte[]>(bytes);
    }

    private static IReadOnlyList<string>? LeafNames(byte[] bank, out string? reason)
    {
        using var stream = new MemoryStream(bank, false);
        return VoiceBankFormat.ReadLeafNames(stream, out reason);
    }

    [Fact]
    public void TheLeafNameIsTheHashInUppercaseHex()
    {
        var name = VoiceBankFormat.LeafName("ol_test_line_01");
        Assert.Equal("0x" + FLHash.CreateID("ol_test_line_01").ToString("X8"), name);
        Assert.Equal(name.ToUpperInvariant().Replace("0X", "0x"), name);
        Assert.Equal(FLHash.CreateID("ol_test_line_01"), VoiceBankFormat.LeafHash(name));
        Assert.Equal(FLHash.CreateID("ol_plain_line"), VoiceBankFormat.LeafHash("ol_plain_line"));
        Assert.Null(VoiceBankFormat.LeafHash("0xNOTHEX"));
        Assert.Equal("0xABC", VoiceBankFormat.LeafName(0xABCu));
    }

    [Fact]
    public void ABankOfThreeLinesPassesTheRetailHeaderRules()
    {
        var bank = Bank(ThreeLeaves());
        Assert.Null(VoiceBankFormat.HeaderProblem(bank));
        Assert.Equal("UTF "u8.ToArray(), bank[..4]);
        Assert.Equal(VoiceBankFormat.Version, BinaryPrimitives.ReadInt32LittleEndian(bank.AsSpan(4)));
        Assert.Equal(VoiceBankFormat.HeaderSize, BinaryPrimitives.ReadInt32LittleEndian(bank.AsSpan(8)));
        Assert.Equal(VoiceBankFormat.EntrySize, BinaryPrimitives.ReadInt32LittleEndian(bank.AsSpan(20)));
        Assert.Equal(Lines.Select(VoiceBankFormat.LeafName), LeafNames(bank, out var reason));
        Assert.Null(reason);
    }

    [Fact]
    public void TheEngineVoiceReaderGetsTheHashesAndTheBytes()
    {
        var leaves = ThreeLeaves();
        var voice = new VoiceUtf("bank", new MemoryStream(Bank(leaves)));
        Assert.Equal(3, voice.AudioFiles.Count);
        for (var i = 0; i < Lines.Length; i++)
            Assert.Equal(leaves[i].Wav, voice.AudioFiles[FLHash.CreateID(Lines[i])]);
    }

    [Fact]
    public void TheBankReaderGetsTheNamesAndTheBytes()
    {
        var leaves = ThreeLeaves();
        var read = VoiceBankWriter.Instance.Read(Bank(leaves), out var reason);
        Assert.Null(reason);
        Assert.NotNull(read);
        Assert.Equal(leaves.Select(l => l.Name), read.Select(l => l.Name));
        Assert.All(leaves.Zip(read), pair => Assert.Equal(pair.First.Wav, pair.Second.Wav));
    }

    [Fact]
    public void TheFormatReaderGetsTheBytesOfEachLeafAndRefusesALeafOutsideTheFile()
    {
        var leaves = ThreeLeaves();
        var bank = Bank(leaves);
        using (var stream = new MemoryStream(bank, false))
        {
            var read = VoiceBankFormat.ReadLeaves(stream, out var reason);
            Assert.Null(reason);
            Assert.NotNull(read);
            Assert.Equal(leaves.Select(l => l.Name), read.Select(l => l.Name));
            Assert.All(leaves.Zip(read), pair => Assert.Equal(pair.First.Wav, pair.Second.Wav));
        }

        // The bytes of the last leaf are at the end of the file. Without half of them, the leaf goes past the end.
        using var cut = new MemoryStream(bank[..^(leaves[^1].Wav.Length / 2)], false);
        Assert.Null(VoiceBankFormat.ReadLeaves(cut, out var cutReason));
        Assert.Equal($"The audio of the leaf {leaves[^1].Name} is outside the file. The game does not read the bank.",
            cutReason);
    }

    [Fact]
    public void APlainLineNameIsALeafName()
    {
        var wav = Wav(12);
        var bank = Bank([new VoiceBankLeaf("ol_plain_line", wav)]);
        Assert.Equal(["ol_plain_line"], LeafNames(bank, out _));
        Assert.Equal(wav, new VoiceUtf("bank", new MemoryStream(bank)).AudioFiles[FLHash.CreateID("ol_plain_line")]);
        Assert.Equal("ol_plain_line", Assert.Single(VoiceBankWriter.Instance.Read(bank, out _)!).Name);
    }

    [Fact]
    public void TheWriterRefusesAnEmptyBankAndBadLeafNames()
    {
        Assert.Null(VoiceBankWriter.Instance.Write([], out var reason));
        Assert.Equal("A voice bank needs at least one line.", reason);

        var wav = Wav(4);
        Assert.Null(VoiceBankWriter.Instance.Write(
            [new VoiceBankLeaf("ol_same", wav), new VoiceBankLeaf(VoiceBankFormat.LeafName("ol_same"), wav)], out reason));
        Assert.StartsWith("The bank already has a leaf for the line hash 0x", reason);
        Assert.Null(VoiceBankWriter.Instance.Write([new VoiceBankLeaf("0xZZ", wav)], out reason));
        Assert.Contains("do not parse", reason);
        Assert.Null(VoiceBankWriter.Instance.Write([new VoiceBankLeaf("two words", wav)], out reason));
        Assert.Contains("printable ASCII", reason);
    }

    [Theory]
    [InlineData(0, "XTF ", "UTF signature")]
    [InlineData(4, "\u0001\u0002\0\0", "version 0x201")]
    [InlineData(20, "\u0030\0\0\0", "node entry size 0x30")]
    public void TheHeaderCheckGivesTheReason(int offset, string bytes, string reason)
    {
        var bank = Bank(ThreeLeaves());
        for (var i = 0; i < bytes.Length; i++)
            bank[offset + i] = (byte)bytes[i];
        Assert.Contains(reason, VoiceBankFormat.HeaderProblem(bank));
        Assert.Null(LeafNames(bank, out var read));
        Assert.Contains(reason, read);
    }

    [Fact]
    public void TheHeaderCheckRefusesAShortFile()
    {
        var bank = Bank(ThreeLeaves());
        Assert.StartsWith("The bank has 20 bytes, and a UTF header has 56.", VoiceBankFormat.HeaderProblem(bank.AsSpan(0, 20)));
        Assert.Null(LeafNames(bank[..20], out var reason));
        Assert.StartsWith("The bank has 20 bytes", reason);
    }

    [Fact]
    public void TheReaderRefusesShortEntriesAndFolderNodes()
    {
        var bank = Bank(ThreeLeaves());
        BinaryPrimitives.WriteInt32LittleEndian(bank.AsSpan(20), 0x0C);
        Assert.Null(VoiceBankFormat.HeaderProblem(bank));
        Assert.Null(LeafNames(bank, out var reason));
        Assert.Contains("entries of 0xC bytes", reason);

        var utf = new EditableUtf();
        var folder = new LUtfNode { Name = "folder", Parent = utf.Root, Children = [] };
        folder.Children.Add(new LUtfNode { Name = "leaf", Parent = folder, Data = Wav(4) });
        utf.Root.Children!.Add(folder);
        using var stream = new MemoryStream();
        Assert.True(utf.Save(stream).IsSuccess);
        Assert.Null(LeafNames(stream.ToArray(), out reason));
        Assert.Contains("folder node \"folder\"", reason);
        Assert.Null(VoiceBankWriter.Instance.Read(stream.ToArray(), out reason));
        Assert.Contains("folder node", reason);
    }

    /// <summary>The bank with a value at a place of its header.</summary>
    private static byte[] WithHeader(int at, int value)
    {
        var bank = Bank(ThreeLeaves());
        BinaryPrimitives.WriteInt32LittleEndian(bank.AsSpan(at), value);
        return bank;
    }

    /// <summary>The bank with a value at a place of its node block.</summary>
    private static byte[] WithNode(Func<byte[], int> at, int value)
    {
        var bank = Bank(ThreeLeaves());
        var nodes = BinaryPrimitives.ReadInt32LittleEndian(bank.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(bank.AsSpan(nodes + at(bank[nodes..])), value);
        return bank;
    }

    private static int FirstLeaf(byte[] nodes) => BinaryPrimitives.ReadInt32LittleEndian(nodes.AsSpan(16));

    /// <summary>A block of the header outside the file refuses the bank, as the engine does. The engine reader then
    /// gives the reason too, and no exception.</summary>
    [Theory]
    [InlineData(12, 0x7FFF0000, "The node block of the bank is outside the file.")]
    [InlineData(32, 0x7FFF0000, "The string block of the bank is outside the file.")]
    [InlineData(36, 0x7FFF0000, "The data block of the bank is outside the file.")]
    [InlineData(36, -4, "The data block of the bank is outside the file.")]
    public void ABlockOutsideTheFileRefusesTheBank(int at, int value, string reason)
    {
        var bank = WithHeader(at, value);

        Assert.Null(LeafNames(bank, out var found));
        Assert.Equal(reason + " The game does not read the bank.", found);
        Assert.Null(VoiceBankWriter.Instance.Read(bank, out found));
        Assert.Equal(reason + " The game does not read the bank.", found);
    }

    /// <summary>A peer offset back to the first leaf, a name outside the string block, and a node entry that ends after
    /// the node block refuse the bank.</summary>
    [Fact]
    public void ABrokenNodeBlockRefusesTheBank()
    {
        var broken = "The node block of the bank is broken. The game does not read the bank.";
        var plain = Bank(ThreeLeaves());
        var nodeSize = BinaryPrimitives.ReadInt32LittleEndian(plain.AsSpan(12));
        var cycle = WithNode(FirstLeaf, FirstLeaf(plain[BinaryPrimitives.ReadInt32LittleEndian(plain.AsSpan(8))..]));
        var name = WithNode(n => FirstLeaf(n) + 4, 0x7FFF0000);
        var end = WithNode(_ => 16, nodeSize - 20);

        foreach (var bank in new[] { cycle, name, end })
        {
            Assert.Null(LeafNames(bank, out var reason));
            Assert.Equal(broken, reason);
        }
    }

    /// <summary>A leaf whose size goes past the data block refuses the line in the engine reader.</summary>
    [Fact]
    public void TheEngineReaderRefusesALeafOutsideTheBank()
    {
        var bank = WithNode(n => FirstLeaf(n) + 24, 0x7FFF0000);

        Assert.NotNull(LeafNames(bank, out _));
        Assert.Null(VoiceBankWriter.Instance.Read(bank, out var reason));
        Assert.Equal($"The data of the line \"{VoiceBankFormat.LeafName(Lines[0])}\" is outside the bank. The game does " +
                     "not play the line.", reason);
    }
}
