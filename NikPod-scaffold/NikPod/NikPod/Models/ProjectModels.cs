using FFMpegCore;
using System.IO;
using System.Text.Json.Serialization;

namespace NikPod.Models;

/// <summary>
/// Root object serialized to the .nik file. Everything the app knows about a
/// podcast project lives here so Open/Save round-trips the full session.
/// Media files are referenced by path (relative to the .nik file when possible),
/// never embedded.
/// </summary>
public class PodcastProject
{
    public int FormatVersion { get; set; } = 1;
    public string Title { get; set; } = "Untitled Podcast";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;

    public List<Attendee> Attendees { get; set; } = new();
    public List<FootageClip> Footage { get; set; } = new();
    public SyncState Sync { get; set; } = new();
    public Transcript Transcript { get; set; } = new();
    public EditPlan Edit { get; set; } = new();
    public ColorSettings Color { get; set; } = new();
    public ExportSettings Export { get; set; } = new();
}

// ── Section 1: Attendees ────────────────────────────────────────────────

public class Attendee
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public bool IsHost { get; set; }
}

// ── Section 2: Raw footage ──────────────────────────────────────────────

public enum ShotSize
{
    ExtremeCloseUp,
    CloseUp,
    MediumCloseUp,
    Medium,
    MediumWide,
    Wide          // e.g. two-shot covering both attendees
}

public class FootageClip
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string FilePath { get; set; } = "";
    /// <summary>One or more attendees visible in this footage.</summary>
    public List<Guid> AttendeeIds { get; set; } = new();
    public ShotSize ShotSize { get; set; } = ShotSize.Medium;
    public double DurationSeconds { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public double FrameRate { get; set; }
}

// ── Section 3: Sync ─────────────────────────────────────────────────────

public class SyncState
{
    /// <summary>Per-clip offset in seconds relative to the master timeline.
    /// Computed by audio cross-correlation, user-adjustable.</summary>
    public Dictionary<Guid, double> OffsetsSeconds { get; set; } = new();
    public bool IsSynced { get; set; }
}

// ── Section 4: Transcript + AI edit ─────────────────────────────────────

public class Transcript
{
    public List<SpeakerCluster> Speakers { get; set; } = new();
    public List<ScriptLine> Lines { get; set; } = new();
}

/// <summary>A diarized voice ("Speaker 1", "Speaker 2") awaiting attendee
/// assignment. SamplePath points to a short audio excerpt the user can play
/// before choosing who this voice belongs to.</summary>
public class SpeakerCluster
{
    public int SpeakerIndex { get; set; }
    public Guid? AssignedAttendeeId { get; set; }
    public string? SampleAudioPath { get; set; }
    public double SampleStartSeconds { get; set; }
}

public class ScriptLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int SpeakerIndex { get; set; }
    public double StartSeconds { get; set; }   // on the master (synced) timeline
    public double EndSeconds { get; set; }
    public string Text { get; set; } = "";

    /// <summary>0–100 importance from Claude; user-adjustable.</summary>
    public int ImportanceScore { get; set; }
    /// <summary>Defining moments are never removed by compression.</summary>
    public bool IsDefiningMoment { get; set; }
    /// <summary>Greyed out in the UI; excluded from the final cut.</summary>
    public bool IsExcluded { get; set; }
    /// <summary>True when the user overrode Claude's include/exclude choice.</summary>
    public bool UserOverride { get; set; }

    [JsonIgnore]
    public double DurationSeconds => EndSeconds - StartSeconds;
}

// ── Section 4f: Shot list ───────────────────────────────────────────────

public class EditPlan
{
    public double? TargetDurationSeconds { get; set; }
    public List<ShotDecision> ShotList { get; set; } = new();
}

/// <summary>One cut in the final video: which footage plays for a span of the
/// master timeline, with optional digital zoom and optional split-screen
/// partner clip. Host is always composited on the RIGHT in a split.</summary>
public class ShotDecision
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
    public Guid FootageId { get; set; }
    /// <summary>1.0 = native framing. >1.0 crops in (digital zoom).</summary>
    public double Zoom { get; set; } = 1.0;
    /// <summary>When set, render side-by-side with this clip. Only valid for
    /// close-up shot sizes. Layout enforces host on the right.</summary>
    public Guid? SplitWithFootageId { get; set; }
    public double SplitZoom { get; set; } = 1.0;
    public bool UserOverride { get; set; }
    public string? Rationale { get; set; }   // Claude's reasoning, shown on hover
}

// ── Section 5: Color ────────────────────────────────────────────────────

public class ColorSettings
{
    public bool AutoCorrectEnabled { get; set; } = true;
    /// <summary>0.0–1.0 intensity of the automated correction.</summary>
    public double CorrectionIntensity { get; set; } = 0.5;

    public string GradePreset { get; set; } = "None"; // e.g. "WarmFilm", "CleanBroadcast"
    public double GradeIntensity { get; set; } = 0.5;
}

// ── Section 6: Export ───────────────────────────────────────────────────

public class ExportSettings
{
    public string OutputFolder { get; set; } = "";
    public bool ExportIndividualTracks { get; set; } = true;
    public int OutputWidth { get; set; } = 1920;
    public int OutputHeight { get; set; } = 1080;
    public double OutputFrameRate { get; set; } = 29.97;
}
