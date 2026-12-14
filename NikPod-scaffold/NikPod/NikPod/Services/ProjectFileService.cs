using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using NikPod.Models;

namespace NikPod.Services;

/// <summary>
/// Owns the .nik file format (JSON) plus the recent-files list.
/// A .nik file is a JSON document; media stays on disk and is referenced by
/// path. On save, paths under the project folder are stored relative so the
/// project survives being moved with its media.
/// </summary>
public class ProjectFileService
{
    public const string Extension = ".nik";
    public const string DialogFilter = "NikPod Podcast (*.nik)|*.nik";
    private const int MaxRecent = 8;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static string RecentListPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "NikPod", "recent.json");

    public void Save(PodcastProject project, string nikPath)
    {
        project.ModifiedUtc = DateTime.UtcNow;
        var dir = Path.GetDirectoryName(Path.GetFullPath(nikPath))!;

        // Store media paths relative to the .nik file where possible.
        foreach (var clip in project.Footage)
            clip.FilePath = MakeRelative(dir, clip.FilePath);

        File.WriteAllText(nikPath, JsonSerializer.Serialize(project, JsonOpts));
        Touch(nikPath);

        // Restore absolute paths for the live session.
        foreach (var clip in project.Footage)
            clip.FilePath = MakeAbsolute(dir, clip.FilePath);
    }

    public PodcastProject Open(string nikPath)
    {
        var json = File.ReadAllText(nikPath);
        var project = JsonSerializer.Deserialize<PodcastProject>(json, JsonOpts)
            ?? throw new InvalidDataException("Not a valid .nik file.");

        var dir = Path.GetDirectoryName(Path.GetFullPath(nikPath))!;
        foreach (var clip in project.Footage)
            clip.FilePath = MakeAbsolute(dir, clip.FilePath);

        Touch(nikPath);
        return project;
    }

    public IReadOnlyList<string> GetRecent()
    {
        try
        {
            if (!File.Exists(RecentListPath)) return Array.Empty<string>();
            var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(RecentListPath)) ?? new();
            return list.Where(File.Exists).ToList();
        }
        catch { return Array.Empty<string>(); }
    }

    private void Touch(string nikPath)
    {
        var list = GetRecent().ToList();
        list.Remove(nikPath);
        list.Insert(0, nikPath);
        if (list.Count > MaxRecent) list.RemoveRange(MaxRecent, list.Count - MaxRecent);

        Directory.CreateDirectory(Path.GetDirectoryName(RecentListPath)!);
        File.WriteAllText(RecentListPath, JsonSerializer.Serialize(list));
    }

    private static string MakeRelative(string baseDir, string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) return path;
        var rel = Path.GetRelativePath(baseDir, path);
        return rel.StartsWith("..") ? path : rel;   // outside project folder: keep absolute
    }

    private static string MakeAbsolute(string baseDir, string path)
        => string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path)
            ? path
            : Path.GetFullPath(Path.Combine(baseDir, path));
}
