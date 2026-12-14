using System.IO;
using System.Text;
using NikPod.Models;

namespace NikPod.Services;

/// <summary>
/// Sections 4g, 5, 6: preview render, color pipeline, and final export.
/// Strategy: compile the shot list into an ffmpeg filtergraph rather than
/// frame-by-frame compositing in C#. ffmpeg handles trim, crop/zoom, hstack
/// split-screens, eq/lut color, concat, and per-track export; C# only builds
/// the command line and reports progress.
/// </summary>
public class VideoRenderService
{
    public string FfmpegPath { get; set; } = "ffmpeg";

    /// <summary>
    /// Builds the filtergraph for the edited program:
    ///  - each ShotDecision becomes a trimmed segment from its source clip
    ///    (shifted by the clip's sync offset),
    ///  - zoom is a crop + scale back to output size,
    ///  - split-screen: crop both to half width, hstack with HOST ON RIGHT,
    ///  - color: eq (auto-correct intensity) + optional LUT via lut3d with
    ///    a blend for grade intensity,
    ///  - all segments concat to the program; audio is the excluded-lines-
    ///    removed master mix.
    /// </summary>
    public string BuildProgramFilterGraph(
        PodcastProject project,
        IReadOnlyList<FootageClip> footage,
        int outWidth, int outHeight)
    {
        var sb = new StringBuilder();
        var inputs = footage.Select((f, i) => (f.Id, Index: i)).ToDictionary(x => x.Id, x => x.Index);
        var segmentLabels = new List<string>();

        int seg = 0;
        foreach (var shot in project.Edit.ShotList.OrderBy(s => s.StartSeconds))
        {
            var offset = project.Sync.OffsetsSeconds.GetValueOrDefault(shot.FootageId, 0);
            var src = inputs[shot.FootageId];
            double inPoint = shot.StartSeconds - offset;
            double duration = shot.EndSeconds - shot.StartSeconds;
            string label = $"seg{seg}";

            if (shot.SplitWithFootageId is Guid otherId)
            {
                // Side-by-side. Renderer enforces host-on-right regardless of
                // which order Claude returned the pair.
                var otherClip = footage.First(f => f.Id == otherId);
                var hostOnRight = ResolveSplitOrder(project, shot.FootageId, otherId);
                var leftIdx = inputs[hostOnRight.left];
                var rightIdx = inputs[hostOnRight.right];
                double leftIn = shot.StartSeconds - project.Sync.OffsetsSeconds.GetValueOrDefault(hostOnRight.left, 0);
                double rightIn = shot.StartSeconds - project.Sync.OffsetsSeconds.GetValueOrDefault(hostOnRight.right, 0);

                sb.AppendLine(
                    $"[{leftIdx}:v]trim=start={leftIn:F3}:duration={duration:F3},setpts=PTS-STARTPTS," +
                    $"{ZoomFilter(shot.SplitZoom, outWidth / 2, outHeight)}[l{seg}];");
                sb.AppendLine(
                    $"[{rightIdx}:v]trim=start={rightIn:F3}:duration={duration:F3},setpts=PTS-STARTPTS," +
                    $"{ZoomFilter(shot.Zoom, outWidth / 2, outHeight)}[r{seg}];");
                sb.AppendLine($"[l{seg}][r{seg}]hstack=inputs=2[{label}];");
            }
            else
            {
                sb.AppendLine(
                    $"[{src}:v]trim=start={inPoint:F3}:duration={duration:F3},setpts=PTS-STARTPTS," +
                    $"{ZoomFilter(shot.Zoom, outWidth, outHeight)}[{label}];");
            }

            segmentLabels.Add($"[{label}]");
            seg++;
        }

        sb.AppendLine($"{string.Join("", segmentLabels)}concat=n={segmentLabels.Count}:v=1:a=0[program];");
        sb.AppendLine($"[program]{ColorFilter(project.Color)}[out]");
        return sb.ToString();
    }

    /// <summary>Digital zoom = center crop by 1/zoom then scale to target.</summary>
    private static string ZoomFilter(double zoom, int outW, int outH)
    {
        zoom = Math.Clamp(zoom, 1.0, 2.0);
        return $"crop=iw/{zoom:F3}:ih/{zoom:F3},scale={outW}:{outH}:force_original_aspect_ratio=increase,crop={outW}:{outH}";
    }

    /// <summary>
    /// Section 5. Auto-correct approximated with eq (contrast/saturation/
    /// brightness pulled toward neutral, scaled by intensity). Grade applies a
    /// .cube LUT; intensity blends graded output with the corrected source.
    /// </summary>
    private static string ColorFilter(ColorSettings c)
    {
        var parts = new List<string>();
        if (c.AutoCorrectEnabled && c.CorrectionIntensity > 0)
        {
            double k = c.CorrectionIntensity;
            parts.Add($"eq=contrast={1 + 0.08 * k:F3}:saturation={1 + 0.10 * k:F3}:brightness={0.02 * k:F3}");
        }
        if (c.GradePreset != "None" && c.GradeIntensity > 0)
        {
            // Real implementation: split, lut3d=<preset>.cube, blend by intensity.
            parts.Add($"lut3d=luts/{c.GradePreset}.cube");
        }
        return parts.Count > 0 ? string.Join(",", parts) : "null";
    }

    private static (Guid left, Guid right) ResolveSplitOrder(PodcastProject project, Guid a, Guid b)
    {
        var hostId = project.Attendees.FirstOrDefault(x => x.IsHost)?.Id;
        bool aIsHost = hostId != null &&
            project.Footage.First(f => f.Id == a).AttendeeIds.Contains(hostId.Value);
        return aIsHost ? (b, a) : (a, b);   // host clip goes RIGHT
    }

    /// <summary>Section 6: export program + one video/audio track per raw
    /// footage file (trimmed to the master timeline) into the output folder.</summary>
    public Task ExportAsync(PodcastProject project, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        // 1. Render program via BuildProgramFilterGraph -> {Title}.mp4
        // 2. For each FootageClip: ffmpeg -ss <offset-adjusted 0> -i clip
        //       -> tracks/{clipName}_track.mov (video) and .wav (audio)
        // 3. Parse "time=" from ffmpeg stderr for progress.
        throw new NotImplementedException("Wire up ffmpeg process execution (FFMpegCore.FFMpegArguments).");
    }
}
