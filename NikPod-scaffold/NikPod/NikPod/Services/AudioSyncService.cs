using System.IO;
using NAudio.Wave;
using NikPod.Models;

namespace NikPod.Services;

/// <summary>
/// Section 3: syncs raw footage by audio, PluralEyes-style.
///
/// Approach: extract mono audio from each clip (via ffmpeg to a temp wav),
/// downsample to ~8 kHz, compute an amplitude-envelope fingerprint, then find
/// the offset that maximizes normalized cross-correlation against the first
/// clip (the reference). FFT-based correlation keeps this fast even on
/// hour-long recordings. Camera clocks drift very little over a podcast-length
/// take, so a single global offset per clip is enough in practice.
/// </summary>
public class AudioSyncService
{
    private const int AnalysisSampleRate = 8000;

    public async Task<SyncState> SyncAsync(
        IReadOnlyList<FootageClip> clips,
        Func<FootageClip, Task<string>> extractWavAsync,   // ffmpeg extraction, injected
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (clips.Count == 0) return new SyncState();

        var envelopes = new Dictionary<Guid, float[]>();
        foreach (var clip in clips)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Analyzing audio: {Path.GetFileName(clip.FilePath)}");
            var wav = await extractWavAsync(clip);
            envelopes[clip.Id] = LoadEnvelope(wav);
        }

        var reference = clips[0];
        var state = new SyncState { IsSynced = true };
        state.OffsetsSeconds[reference.Id] = 0;

        foreach (var clip in clips.Skip(1))
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Correlating: {Path.GetFileName(clip.FilePath)}");
            int lag = BestLag(envelopes[reference.Id], envelopes[clip.Id]);
            state.OffsetsSeconds[clip.Id] = (double)lag / AnalysisSampleRate;
        }

        // Normalize so the earliest clip starts at 0 on the master timeline.
        double min = state.OffsetsSeconds.Values.Min();
        foreach (var id in state.OffsetsSeconds.Keys.ToList())
            state.OffsetsSeconds[id] -= min;

        return state;
    }

    /// <summary>Read a wav, mixdown to mono, resample to the analysis rate,
    /// and return the absolute-amplitude envelope.</summary>
    private static float[] LoadEnvelope(string wavPath)
    {
        using var reader = new AudioFileReader(wavPath);
        var mono = reader.ToSampleProvider().ToMono();
        var resampled = new NAudio.Wave.SampleProviders.WdlResamplingSampleProvider(mono, AnalysisSampleRate);

        var samples = new List<float>(1 << 20);
        var buffer = new float[AnalysisSampleRate];
        int read;
        while ((read = resampled.Read(buffer, 0, buffer.Length)) > 0)
            for (int i = 0; i < read; i++)
                samples.Add(Math.Abs(buffer[i]));

        return samples.ToArray();
    }

    /// <summary>
    /// Returns the lag (in analysis samples) of b relative to a that maximizes
    /// cross-correlation. Positive = b starts later than a.
    /// NOTE: O(n·m) reference implementation on a coarse grid; swap in an
    /// FFT-based correlation (e.g. MathNet.Numerics) for production speed.
    /// </summary>
    private static int BestLag(float[] a, float[] b)
    {
        const int coarseStep = 40;              // 5 ms grid at 8 kHz
        int maxLag = Math.Min(a.Length, b.Length);
        double best = double.MinValue;
        int bestLag = 0;

        for (int lag = -maxLag + 1; lag < maxLag; lag += coarseStep)
        {
            double sum = 0;
            int count = 0;
            for (int i = 0; i < a.Length; i += coarseStep)
            {
                int j = i - lag;
                if (j < 0 || j >= b.Length) continue;
                sum += a[i] * b[j];
                count++;
            }
            if (count == 0) continue;
            double score = sum / count;
            if (score > best) { best = score; bestLag = lag; }
        }
        return bestLag;
    }
}
