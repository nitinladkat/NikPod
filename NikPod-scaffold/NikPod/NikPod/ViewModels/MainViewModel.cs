using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using NikPod.Models;
using NikPod.Services;

namespace NikPod.ViewModels;

/// <summary>
/// Root view model. Kept intentionally thin: each section grows into its own
/// child view model (FootageSectionViewModel, SyncSectionViewModel, ...) as
/// the views are built out.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private readonly ProjectFileService _files = new();

    [ObservableProperty] private PodcastProject _project = new();
    [ObservableProperty] private string? _projectPath;
    [ObservableProperty] private double _targetMinutes = 45;

    public ObservableCollection<Attendee> Attendees { get; } = new();
    public ObservableCollection<string> RecentFiles { get; } = new();
    public ObservableCollection<string> GradePresets { get; } =
        new() { "None", "CleanBroadcast", "WarmFilm", "MoodyContrast" };

    // Placeholders for the section child views (bind ContentControls in XAML).
    public object? FootageSection { get; set; }
    public object? SyncSection { get; set; }
    public object? ScriptSection { get; set; }
    public object? ShotListSection { get; set; }

    public string IncludedDurationDisplay
    {
        get
        {
            var total = Project.Transcript.Lines.Where(l => !l.IsExcluded).Sum(l => l.DurationSeconds);
            return TimeSpan.FromSeconds(total).ToString(@"hh\:mm\:ss");
        }
    }

    public MainViewModel()
    {
        foreach (var f in _files.GetRecent()) RecentFiles.Add(f);
    }

    // ── File menu ───────────────────────────────────────────────────────

    [RelayCommand]
    private void NewProject()
    {
        Project = new PodcastProject();
        ProjectPath = null;
        Attendees.Clear();
    }

    [RelayCommand]
    private void OpenProject()
    {
        var dlg = new OpenFileDialog { Filter = ProjectFileService.DialogFilter };
        if (dlg.ShowDialog() == true) Load(dlg.FileName);
    }

    [RelayCommand]
    private void OpenRecent(string path) => Load(path);

    [RelayCommand]
    private void SaveProject()
    {
        if (ProjectPath is null)
        {
            var dlg = new SaveFileDialog
            {
                Filter = ProjectFileService.DialogFilter,
                DefaultExt = ProjectFileService.Extension,
                FileName = Project.Title
            };
            if (dlg.ShowDialog() != true) return;
            ProjectPath = dlg.FileName;
        }
        Project.Attendees = Attendees.ToList();
        _files.Save(Project, ProjectPath);
    }

    [RelayCommand]
    private void CloseProject() => NewProject();   // TODO: dirty-check prompt

    [RelayCommand]
    private void Exit() => Application.Current.Shutdown();

    private void Load(string path)
    {
        Project = _files.Open(path);
        ProjectPath = path;
        Attendees.Clear();
        foreach (var a in Project.Attendees) Attendees.Add(a);
    }

    // ── Section commands (wired to services; bodies grow with the views) ─

    [RelayCommand] private void AddAttendee() => Attendees.Add(new Attendee { IsHost = Attendees.Count == 0 });
    [RelayCommand] private void RemoveAttendee(Attendee a) => Attendees.Remove(a);

    [RelayCommand] private void AddFootage() { /* OpenFileDialog (multi) -> ffprobe metadata -> Project.Footage */ }
    [RelayCommand] private async Task SyncByAudio() { /* AudioSyncService.SyncAsync */ await Task.CompletedTask; }
    [RelayCommand] private async Task Transcribe() { /* TranscriptionService.TranscribeAsync */ await Task.CompletedTask; }
    [RelayCommand] private async Task ScoreImportance() { /* ClaudeService.ScoreImportanceAsync */ await Task.CompletedTask; }
    [RelayCommand] private async Task Compress() { /* ClaudeService.CompressAsync(TargetMinutes * 60) */ await Task.CompletedTask; }
    [RelayCommand] private async Task BuildShotList() { /* ClaudeService.BuildShotListAsync */ await Task.CompletedTask; }
    [RelayCommand] private void PreviewColor() { /* VideoRenderService low-res preview */ }
    [RelayCommand] private async Task Export() { /* VideoRenderService.ExportAsync */ await Task.CompletedTask; }
}
