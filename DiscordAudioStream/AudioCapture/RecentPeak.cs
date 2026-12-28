using System.Diagnostics;

namespace DiscordAudioStream.AudioCapture;

/// <summary>The highest volume of the last seconds. The clicks of the cat are too short to see the current volume.</summary>
internal sealed class RecentPeak
{
    private const int PERIOD_MS = 10_000;

    private readonly Queue<(long Time, float Volume)> volumes = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();

    /// <summary>From 0 to 1.</summary>
    public float Value => volumes.Count == 0 ? 0 : volumes.Max(v => v.Volume);

    public void Add(float volume)
    {
        volumes.Enqueue((clock.ElapsedMilliseconds, volume));
        while (volumes.Peek().Time < clock.ElapsedMilliseconds - PERIOD_MS)
        {
            _ = volumes.Dequeue();
        }
    }

    public void Reset()
    {
        volumes.Clear();
    }
}
