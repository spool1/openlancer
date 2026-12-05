using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using OpenLancer.Data.Audio;
using OpenLancer.Runtime.Audio;
using OpenLancer.Studio;

namespace OpenLancer.Editor;

/// <summary>
/// The lengths of the audio of comm lines in seconds, for the rows of the mission studio and the trigger cards. A thread
/// of its own measures each audio once, with the engine decoder, so a length is NaN until it is known. The key is the
/// content of the WAV bytes. So a later read of the same bank keeps the lengths, and only a new audio waits for its
/// length.
/// </summary>
internal sealed class AudioLengths
{
    private readonly object gate = new();
    private readonly Dictionary<(int Length, int Hash), double> known = [];
    private readonly Queue<((int Length, int Hash) Key, byte[] Wav)> waiting = [];
    private readonly HashSet<(int Length, int Hash)> queued = [];

    // The key of each array that a caller gave, so the hash of an array runs once.
    private readonly ConditionalWeakTable<byte[], StrongBox<(int, int)>> keys = new();
    private bool running;

    /// <summary>
    /// The length of WAV bytes in seconds: NaN while it is not known, and a negative number when the decoder cannot read
    /// the audio. The first call for new audio starts the measure on a thread of its own.
    /// </summary>
    public double Of(byte[] wav)
    {
        var key = keys.GetValue(wav, bytes => new StrongBox<(int, int)>(KeyOf(bytes))).Value;
        lock (gate)
        {
            if (known.TryGetValue(key, out var seconds))
            {
                return seconds;
            }

            if (queued.Add(key))
            {
                waiting.Enqueue((key, wav));
                if (!running)
                {
                    running = true;
                    OwnThread.Run(Measure);
                }
            }
        }

        return double.NaN;
    }

    /// <summary>The length of WAV bytes in seconds from the engine decoder, or -1 when it cannot read them.</summary>
    internal static double LengthOf(byte[] wav) =>
        AudioImport.Describe(new AudioSource("line.wav", wav, ""), out _)?.Seconds ?? -1;

    /// <summary>Forgets the lengths. Call it when the profile closes.</summary>
    public void Reset()
    {
        lock (gate)
        {
            known.Clear();
        }
    }

    private static (int, int) KeyOf(byte[] wav)
    {
        var hash = new HashCode();
        hash.AddBytes(wav);
        return (wav.Length, hash.ToHashCode());
    }

    /// <summary>Measures the waiting audio, one at a time, until no audio waits.</summary>
    private void Measure()
    {
        while (true)
        {
            ((int, int) Key, byte[] Wav) next;
            lock (gate)
            {
                if (!waiting.TryDequeue(out next))
                {
                    running = false;
                    return;
                }
            }

            var seconds = LengthOf(next.Wav);
            lock (gate)
            {
                known[next.Key] = seconds;
                queued.Remove(next.Key);
            }
        }
    }
}
