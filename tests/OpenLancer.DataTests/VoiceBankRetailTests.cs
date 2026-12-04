using System;
using System.Buffers.Binary;
using System.IO;
using OpenLancer.Data.Audio;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The voice banks of vanilla 1.1 and HD Edition 0.7.1 against <see cref="VoiceBankFormat"/>. Each bank passes the
/// header rules and has the node entry size of the bank writer. Each leaf name parses, and each leaf name in the
/// <c>0x</c> form has the form of <see cref="VoiceBankFormat.LeafName(string)"/>. So the games find the leaves that the
/// writer names. The tests only read the game data. They skip without it.
/// </summary>
public sealed class VoiceBankRetailTests(ITestOutputHelper output)
{
    [Fact]
    public void TheVanillaBanksHaveTheFormOfTheWriter() => CheckBanks(GameDataPaths.RequireBase());

    [Fact]
    public void TheHdEditionBanksHaveTheFormOfTheWriter() => CheckBanks(GameDataPaths.RequireHde());

    private void CheckBanks(string root)
    {
        var folder = Path.Combine(root, "DATA", "AUDIO");
        int banks = 0, leaves = 0, plain = 0, shortHashes = 0;
        foreach (var path in Directory.EnumerateFiles(folder, "*.utf", SearchOption.TopDirectoryOnly))
        {
            var bank = Path.GetFileName(path);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var header = new byte[VoiceBankFormat.HeaderSize];
            stream.ReadExactly(header);
            Assert.Null(VoiceBankFormat.HeaderProblem(header));
            // Most retail banks put the string block before the node block, and the reader takes a node block at
            // any place in the file. So only the entry size is the same as in a bank of the writer.
            Assert.True(VoiceBankFormat.EntrySize == BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(20)),
                $"{bank}: the node entry size is not 0x2C.");

            var names = VoiceBankFormat.ReadLeafNames(stream, out var reason);
            Assert.True(names != null, $"{bank}: {reason}");
            Assert.NotEmpty(names);
            banks++;
            foreach (var name in names)
            {
                leaves++;
                var hash = VoiceBankFormat.LeafHash(name);
                Assert.True(hash != null, $"{bank}: the leaf name {name} does not parse.");
                if (!name.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    plain++;
                    continue;
                }
                if (hash < 0x10000000)
                    shortHashes++;
                Assert.True(VoiceBankFormat.LeafName(hash.Value) == name,
                    $"{bank}: the leaf name {name} does not have the form that the writer gives.");
            }
        }
        output.WriteLine($"{banks} banks, {leaves} leaves, {plain} plain leaf names, {shortHashes} hashes below 0x10000000.");
        Assert.True(banks > 100, $"Only {banks} banks in {folder}.");
    }
}
