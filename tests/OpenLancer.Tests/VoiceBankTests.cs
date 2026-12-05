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
}
