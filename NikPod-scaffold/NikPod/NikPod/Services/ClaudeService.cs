using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using NikPod.Models;

namespace NikPod.Services;

/// <summary>
/// All Claude API calls: importance scoring (4d), script compression (4e),
/// and shot-list generation (4f). Each method sends the script as structured
/// JSON, asks for JSON back, and applies the result to the project model.
/// Line IDs (not text matching) are the contract between request and response.
/// </summary>
public class ClaudeService
{
    private readonly HttpClient _http;
    private const string Endpoint = "https://api.anthropic.com/v1/messages";
    private const string Model = "claude-sonnet-4-6";

    public ClaudeService(string apiKey)
    {
        _http = new HttpClient();
        _http.DefaultRequestHeaders.Add("x-api-key", apiKey);
        _http.DefaultRequestHeaders.Add("anthropic-version", "2023-06-01");
    }

    // ── 4d: importance scoring ──────────────────────────────────────────

    public async Task ScoreImportanceAsync(Transcript transcript, CancellationToken ct = default)
    {
        var payload = transcript.Lines.Select(l => new { id = l.Id, speaker = l.SpeakerIndex, text = l.Text });

        var prompt = $$"""
            You are scoring lines from a podcast transcript for editorial importance.
            Score each line 0-100 for how essential it is to the conversation.
            Defining moments (a revelation, an emotional peak, the thesis of a story,
            a surprising admission) should score 85+. Filler, crosstalk, and small
            talk score low.

            Respond ONLY with a JSON array, no markdown fences:
            [{"id":"<line id>","score":<0-100>,"defining":<true|false>}]

            Lines:
            {{JsonSerializer.Serialize(payload)}}
            """;

        var results = await CallForJsonAsync<List<ImportanceResult>>(prompt, maxTokens: 8000, ct);
        var byId = transcript.Lines.ToDictionary(l => l.Id);
        foreach (var r in results)
            if (byId.TryGetValue(r.Id, out var line))
            {
                line.ImportanceScore = r.Score;
                line.IsDefiningMoment = r.Defining;
            }
    }

    // ── 4e: compression to target duration ──────────────────────────────

    public async Task CompressAsync(Transcript transcript, double targetSeconds, CancellationToken ct = default)
    {
        var payload = transcript.Lines.Select(l => new
        {
            id = l.Id,
            speaker = l.SpeakerIndex,
            seconds = Math.Round(l.DurationSeconds, 1),
            score = l.ImportanceScore,
            defining = l.IsDefiningMoment,
            locked = l.UserOverride,          // respect manual include/exclude
            excluded = l.IsExcluded,
            text = l.Text
        });

        var prompt = $$"""
            You are compressing a podcast episode to approximately {{targetSeconds}} seconds.
            Choose which line IDs to EXCLUDE. Rules, in priority order:
            1. NEVER exclude lines where "defining" is true.
            2. NEVER change lines where "locked" is true; keep their current excluded state.
            3. The conversation must remain continuous and coherent: a question that
               stays included must keep its answer; do not orphan references.
            4. Preserve pacing: prefer trimming whole tangents over scattering many
               tiny cuts that make the edit feel choppy.
            5. Total included duration should land within 5% of the target.

            Respond ONLY with a JSON array of the line IDs to exclude, no markdown fences:
            ["id1","id2",...]

            Lines:
            {{JsonSerializer.Serialize(payload)}}
            """;

        var excludeIds = (await CallForJsonAsync<List<Guid>>(prompt, maxTokens: 8000, ct)).ToHashSet();
        foreach (var line in transcript.Lines.Where(l => !l.UserOverride && !l.IsDefiningMoment))
            line.IsExcluded = excludeIds.Contains(line.Id);
    }

    // ── 4f: shot list ───────────────────────────────────────────────────

    public async Task<List<ShotDecision>> BuildShotListAsync(
        Transcript transcript,
        IReadOnlyList<FootageClip> footage,
        IReadOnlyList<Attendee> attendees,
        CancellationToken ct = default)
    {
        var host = attendees.FirstOrDefault(a => a.IsHost);

        var footagePayload = footage.Select(f => new
        {
            id = f.Id,
            shotSize = f.ShotSize.ToString(),
            attendees = f.AttendeeIds.Select(a => attendees.First(x => x.Id == a).Name)
        });

        var linesPayload = transcript.Lines.Where(l => !l.IsExcluded).Select(l => new
        {
            id = l.Id,
            start = Math.Round(l.StartSeconds, 2),
            end = Math.Round(l.EndSeconds, 2),
            speaker = attendees.ElementAtOrDefault(l.SpeakerIndex)?.Name ?? $"Speaker {l.SpeakerIndex}",
            score = l.ImportanceScore,
            text = l.Text
        });

        var prompt = $$"""
            You are directing camera cuts for a two-person podcast discussing serious
            topics. Build a shot list covering the included script lines.

            Direction principles:
            - Default to the speaker's camera; cut to the listener for meaningful
              reactions during emotionally heavy answers.
            - Serious/intimate moments call for tighter shot sizes (CloseUp,
              MediumCloseUp); use Wide shots to reset after intense passages or on
              topic changes. Match shot size to emotional weight of the text.
            - You may apply digital zoom between 1.0 and 1.4 to tighten a shot.
            - CloseUp shots of both people may be combined side-by-side
              ("splitWith") for peak defining moments. The host is {{host?.Name ?? "unknown"}}
              and MUST be on the right side of any split (the renderer enforces
              this; just pick the two clip ids).
            - Avoid cutting more than once per line unless the line is long.
            - Vary shots; never hold one camera longer than ~25 seconds.

            Respond ONLY with a JSON array, no markdown fences:
            [{"start":<sec>,"end":<sec>,"footageId":"<id>","zoom":<1.0-1.4>,
              "splitWithFootageId":"<id or null>","rationale":"<short reason>"}]

            Footage available:
            {{JsonSerializer.Serialize(footagePayload)}}

            Script:
            {{JsonSerializer.Serialize(linesPayload)}}
            """;

        var raw = await CallForJsonAsync<List<ShotDecisionDto>>(prompt, maxTokens: 8000, ct);
        return raw.Select(d => new ShotDecision
        {
            StartSeconds = d.Start,
            EndSeconds = d.End,
            FootageId = d.FootageId,
            Zoom = Math.Clamp(d.Zoom, 1.0, 1.4),
            SplitWithFootageId = d.SplitWithFootageId,
            Rationale = d.Rationale
        }).ToList();
    }

    // ── plumbing ────────────────────────────────────────────────────────

    private async Task<T> CallForJsonAsync<T>(string prompt, int maxTokens, CancellationToken ct)
    {
        var request = new
        {
            model = Model,
            max_tokens = maxTokens,
            messages = new[] { new { role = "user", content = prompt } }
        };

        var response = await _http.PostAsJsonAsync(Endpoint, request, ct);
        response.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var text = doc.RootElement.GetProperty("content")
            .EnumerateArray()
            .Where(b => b.GetProperty("type").GetString() == "text")
            .Select(b => b.GetProperty("text").GetString())
            .FirstOrDefault() ?? "";

        text = text.Replace("```json", "").Replace("```", "").Trim();
        return JsonSerializer.Deserialize<T>(text, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidOperationException("Claude returned unparseable JSON.");
    }

    private record ImportanceResult(Guid Id, int Score, bool Defining);
    private record ShotDecisionDto(double Start, double End, Guid FootageId,
        double Zoom, Guid? SplitWithFootageId, string? Rationale);
}
