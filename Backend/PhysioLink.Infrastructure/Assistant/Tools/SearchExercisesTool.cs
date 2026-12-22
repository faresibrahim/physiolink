using System.Text.Json;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.DTOs.Exercises;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Enums;

namespace PhysioLink.Infrastructure.Assistant.Tools;

// Finds exercises in the library (the same cached catalog as the Exercises page), so
// propose_assignment gets an id instead of a guess. The catalog is shared by every clinic
// and its names are English: the model searches in English, whatever the user wrote.
public class SearchExercisesTool(IAdminExerciseService exercises) : IAssistantTool
{
    public const int MaxResults = 8;
    private const int MaxQueryLength = 100;

    public ToolDefinition Definition { get; } = new(
        Name: "search_exercises",
        Description:
            "Finds exercises in the clinic's exercise library. Exercise names are in English: if the user wrote in Arabic " +
            "or used an everyday word, search with the English exercise term (سكوات → squat, جسر → bridge). " +
            "For a body part, use category instead of query. " +
            "match is 'Exact' when a name is just what was searched, 'All words' when every word was found in the names, " +
            "'Some words' when only some were. If one exercise clearly fits, use it. If several do, ask the user which one, " +
            "naming at most 5; never pick one yourself. total can be larger than the exercises listed: ask for more detail.",
        InputSchemaJson: """
        {
          "type": "object",
          "properties": {
            "query": { "type": "string", "description": "English words from the exercise name, e.g. 'wall squat'." },
            "category": { "type": "string", "enum": ["Shoulder", "Elbow", "Wrist", "Spine", "Core", "Hip", "Knee", "Ankle"],
                          "description": "Only exercises for this body part." }
          }
        }
        """);

    public async Task<string> ExecuteAsync(JsonElement input, CancellationToken ct)
    {
        // The model's input is untrusted: validate it.
        string? query = null;
        if (input.TryGetProperty("query", out var q) && q.ValueKind != JsonValueKind.Null)
        {
            if (q.ValueKind != JsonValueKind.String) return "Error: 'query' must be text.";
            query = q.GetString()!.Trim();
            if (query.Length > MaxQueryLength) return $"Error: 'query' must be at most {MaxQueryLength} characters.";
            if (query.Length == 0) query = null;
        }

        ExerciseCategory? category = null;
        if (input.TryGetProperty("category", out var c) && c.ValueKind != JsonValueKind.Null)
        {
            // By name only: Enum.TryParse would also take "7".
            var name = c.ValueKind == JsonValueKind.String
                ? Enum.GetNames<ExerciseCategory>().FirstOrDefault(n => n.Equals(c.GetString()!.Trim(), StringComparison.OrdinalIgnoreCase))
                : null;
            if (name is null)
                return "Error: 'category' must be one of " + string.Join(", ", Enum.GetNames<ExerciseCategory>()) + ".";
            category = Enum.Parse<ExerciseCategory>(name);
        }

        if (query is null && category is null) return "Error: give 'query', 'category', or both.";

        var all = await exercises.GetAllAsync(category: category?.ToString());
        var (kind, found) = query is null ? ("All words", all) : Match(all, query);

        return JsonSerializer.Serialize(new
        {
            match = found.Count == 0 ? "None" : kind,
            total = found.Count,
            exercises = found.Take(MaxResults).Select(e => new
            {
                exerciseId = e.ExerciseId,
                name = e.Name,
                category = e.Category.ToString(),
                difficulty = e.Difficulty.ToString(),
                defaultSets = e.Sets,
                defaultReps = e.Reps
            })
        });
    }

    // Exact names first, then names with every searched word, then names with the most of
    // them. A word matches the start of a name word, ignoring a plural s ("squats").
    public static (string Kind, List<AdminExerciseDto> Found) Match(List<AdminExerciseDto> all, string query)
    {
        var wanted = Words(query);
        if (wanted.Count == 0) return ("None", []);

        var scored = all
            .Select(e =>
            {
                var words = Words(e.Name);
                var hits = wanted.Count(w => words.Any(n => n.StartsWith(w, StringComparison.Ordinal)));
                var exact = hits == wanted.Count && words.Count == wanted.Count;
                return (Exercise: e, Hits: hits, Exact: exact);
            })
            .Where(x => x.Hits > 0)
            .OrderByDescending(x => x.Exact)
            .ThenByDescending(x => x.Hits)
            .ThenBy(x => x.Exercise.Name.Length)
            .ThenBy(x => x.Exercise.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (scored.Count == 0) return ("None", []);
        if (scored[0].Exact)
            return ("Exact", scored.Where(x => x.Hits == wanted.Count).Select(x => x.Exercise).ToList());
        if (scored[0].Hits == wanted.Count)
            return ("All words", scored.Where(x => x.Hits == wanted.Count).Select(x => x.Exercise).ToList());
        return ("Some words", scored.Select(x => x.Exercise).ToList());
    }

    private static List<string> Words(string text) =>
        new string(text.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(Singular)
            .Distinct()
            .ToList();

    // "squats" -> "squat", "raises" -> "raise"; "press" and "abs" stay.
    private static string Singular(string word) =>
        word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal) ? word[..^1] : word;
}
