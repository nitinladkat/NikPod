# NikPod: Architecture and Build Plan

WPF, C#, .NET 8. A vertical, scroll-down workflow that takes multicam podcast footage from ingest to finished episode, with Claude doing the editorial heavy lifting.

## The honest difficulty map

NikPod is six products in one. Ranked by difficulty:

| Area | Difficulty | Approach |
|---|---|---|
| Project format, menus, attendees UI | Easy | Done in scaffold (.nik = JSON, relative media paths) |
| Footage ingest + playback | Easy-Medium | ffprobe for metadata, WPF MediaElement for playback |
| Audio sync | Medium | Envelope cross-correlation (PluralEyes technique), implemented in AudioSyncService |
| Transcription | Medium | Whisper.net locally, free and offline |
| Speaker identification | Medium-Hard | v1 shortcut: loudest camera track wins per segment. Real diarization later |
| Claude scoring / compression / shot list | Medium | ClaudeService implemented: JSON in, JSON out, line IDs as the contract |
| Video render + color + split screen | Hard | Do not composite frames in C#. Compile the shot list into an ffmpeg filtergraph |
| Frame-accurate preview player | Hard | v1: MediaElement over a pre-rendered low-res proxy. v2: custom presentation clock |

## Key decisions baked into the scaffold

**ffmpeg is the render engine, C# is the brain.** VideoRenderService.BuildProgramFilterGraph turns ShotDecisions into trim, crop (zoom), hstack (split screen), eq and lut3d (color), and concat. This gets you correctness in weeks instead of months. Ship ffmpeg.exe alongside the app (LGPL build) or prompt for a path on first run.

**Host on the right is enforced in the renderer, not just in the prompt.** ResolveSplitOrder checks which clip contains the host attendee and orders the hstack accordingly. Never trust the model with an invariant you can enforce in code.

**Line IDs are the AI contract.** Every ScriptLine has a Guid. Claude receives IDs and returns IDs. No fuzzy text matching, no corruption when two lines have the same words.

**User overrides are sticky.** UserOverride on a line means compression must not touch it; the prompt says so and the C# applies results only to non-overridden, non-defining lines. Same belt and suspenders.

**Sync is one offset per clip.** Consumer cameras drift a few ms over an hour, invisible in a podcast edit. The bar graph UI (section 3) is literally the data model: X = offset, width = duration.

## Speaker identification, the pragmatic path

For a two-camera podcast, each person has their own mic and camera. So:

1. Extract per-clip audio, apply sync offsets.
2. For each transcript segment, compute RMS energy in each clip's audio over that span.
3. Loudest track = that clip's attendee is speaking.

This is 50 lines of NAudio code and works remarkably well for exactly your recording setup. Full diarization (pyannote via a bundled Python sidecar, or Azure Speech with diarization) is a v2 feature for single-track imports. The SpeakerCluster model already supports either path, including the audio sample the user plays before assigning attendees.

## Playback with script highlight (sections 2, 4g, 5)

MediaElement raises position via a DispatcherTimer (250 ms is fine). Binary-search the ScriptLine list for the line containing the current time, set an IsCurrent flag, and let the ScriptEditorView ScrollIntoView + highlight it. Same component serves raw footage playback, edited preview, and color preview; only the media source changes.

For the edited preview specifically: render a fast 540p proxy of the program (ffmpeg preset ultrafast) whenever the shot list changes, and play that. Trying to do live multi-source cutting in WPF is where this project would go to die.

## Claude API notes

- ClaudeService uses claude-sonnet-4-6 via /v1/messages, asks for raw JSON, strips fences defensively.
- A 2-hour transcript can exceed one request. Chunk scoring by ~150 lines; compression needs the whole script, so send compact fields (id, seconds, score, defining, locked) and keep text truncated to ~140 chars per line if you hit limits.
- Never ship your API key inside the app (see monetization).

## Suggested build order

1. Milestone 1, the spine: attendees, footage ingest with ffprobe, .nik save/open/recent, playback. Already scaffolded; make it run.
2. Milestone 2, sync: temp wav extraction, AudioSyncService, bar-graph timeline with drag-to-nudge.
3. Milestone 3, transcript: Whisper.net, RMS speaker assignment, sample playback, attendee mapping UI.
4. Milestone 4, the AI edit: scoring, compression with grey-out and overrides, live total-duration readout.
5. Milestone 5, shot list + proxy preview with script highlight.
6. Milestone 6, color + export with per-track output.

Each milestone is independently demoable, which matters for staying motivated on a project this size.

## Monetization

Realistic options for a WPF desktop app:

- **Microsoft Store**: simplest path; Microsoft handles payment, licensing, and updates for a revenue cut. One-time purchase or subscription.
- **Direct sales with a licensing service** (Paddle, Lemon Squeezy, Keygen): more control and better margins; Paddle and Lemon Squeezy act as merchant of record and handle global sales tax for you.
- **Free app, bring-your-own Claude API key**: users paste their own Anthropic key (stored via Windows DPAPI, never hardcoded). You avoid AI costs entirely and can charge only for the app.
- **Subscription with bundled AI**: you proxy Claude calls through your own small backend that holds the key and meters usage. Required if you do not want users managing keys, but it means running a server and absorbing token costs into pricing.

Start with bring-your-own-key plus a one-time license through Paddle or the Store: zero marginal cost, no backend, and the AI features are what justify the price. One practical note since revenue from a side project can have immigration and employment implications depending on your situation, it is worth a quick check with an immigration attorney on how app income should be structured before you flip the switch, the same question you looked at for the podcast.

## What is in this scaffold

```
NikPod/
  NikPod.csproj            net8.0-windows, NAudio, FFMpegCore, Whisper.net, MVVM Toolkit
  App.xaml                 dark studio theme, palette, section styles
  MainWindow.xaml          File menu + the six scrolling sections
  Models/ProjectModels.cs  full .nik schema: attendees, footage, sync, transcript,
                           shot list, color, export
  Services/
    ProjectFileService.cs  .nik save/open, relative paths, recent files
    AudioSyncService.cs    envelope cross-correlation sync (working reference impl)
    TranscriptionService.cs Whisper.net pipeline + speaker assignment strategy
    ClaudeService.cs       scoring, compression, shot list: complete prompts and parsing
    VideoRenderService.cs  ffmpeg filtergraph compiler: zoom, split (host right), color
  ViewModels/MainViewModel.cs  file menu commands working, section commands stubbed
```
