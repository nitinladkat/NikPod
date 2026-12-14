using System.IO;
using NikPod.Models;
using Whisper.net;

namespace NikPod.Services;

/// <summary>
/// Section 4a–4c: transcription + speaker separation.
///
/// Transcription runs locally with Whisper.net (segment-level timestamps).
/// For "who is talking", the pragmatic v1 shortcut for a two-camera podcast:
/// each attendee usually has their own mic/camera track, so the loudest track
/// during a segment identifies the speaker. That avoids shipping a full
/// diarization model. A later version can add real diarization (pyannote via
/// a sidecar process, or a cloud STT with diarization) for single-track audio.
/// </summary>
public class TranscriptionService
{
    private readonly string _modelPath;

    public TranscriptionService(string modelPath = "ggml-base.en.bin")
        => _modelPath = modelPath;

    public async Task<Transcript> TranscribeAsync(
        string masterWavPath,
        IReadOnlyList<(Guid clipId, string wavPath, double offsetSeconds)> perClipAudio,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var transcript = new Transcript();

        progress?.Report("Loading Whisper model…");
        using var factory = WhisperFactory.FromPath(_modelPath);
        await using var processor = factory.CreateBuilder()
            .WithLanguage("en")
            .Build();

        progress?.Report("Transcribing…");
        await using var stream = File.OpenRead(masterWavPath);

        await foreach (var seg in processor.ProcessAsync(stream, ct))
        {
            var line = new ScriptLine
            {
                StartSeconds = seg.Start.TotalSeconds,
                EndSeconds = seg.End.TotalSeconds,
                Text = seg.Text.Trim(),
                SpeakerIndex = 0   // assigned below
            };
            if (!string.IsNullOrWhiteSpace(line.Text))
                transcript.Lines.Add(line);
        }

        progress?.Report("Separating speakers…");
        AssignSpeakersByTrackEnergy(transcript, perClipAudio);
        BuildSpeakerSamples(transcript, perClipAudio);
        return transcript;
    }

    /// <summary>
    /// For each line, measure RMS energy in each clip's audio over the line's
    /// time span (shifted by the clip's sync offset) and assign the speaker
    /// index of the loudest track. Stub: implement RMS windowing with NAudio.
    /// </summary>
    private static void AssignSpeakersByTrackEnergy(
        Transcript transcript,
        IReadOnlyList<(Guid clipId, string wavPath, double offsetSeconds)> perClipAudio)
    {
        // TODO: real RMS comparison. Placeholder alternates 0/1 so the UI is testable.
        for (int i = 0; i < transcript.Lines.Count; i++)
            transcript.Lines[i].SpeakerIndex = i % Math.Max(1, perClipAudio.Count);
    }

    /// <summary>Pick a clean few-second excerpt per speaker so the user can
    /// listen before assigning attendees (section 4c).</summary>
    private static void BuildSpeakerSamples(
        Transcript transcript,
        IReadOnlyList<(Guid clipId, string wavPath, double offsetSeconds)> perClipAudio)
    {
        foreach (var speakerIdx in transcript.Lines.Select(l => l.SpeakerIndex).Distinct())
        {
            // Longest line for this speaker makes the best sample.
            var sample = transcript.Lines
                .Where(l => l.SpeakerIndex == speakerIdx)
                .OrderByDescending(l => l.DurationSeconds)
                .First();

            transcript.Speakers.Add(new SpeakerCluster
            {
                SpeakerIndex = speakerIdx,
                SampleStartSeconds = sample.StartSeconds
                // SampleAudioPath: extract [StartSeconds, StartSeconds+5s] via ffmpeg.
            });
        }
    }
}
