using System.Globalization;
using System.Text.Json;
using PhysioLink.AdminPanel.Localization;
using PhysioLink.AdminPanel.Services;

namespace PhysioLink.AdminPanel;

// Template text and stored values, in the panel's current language.
// Content is clinical data: these helpers only format it for display.
public static class ClinicalNoteText
{
    public static string Pick(string en, string ar) =>
        PanelLanguages.IsArabic && !string.IsNullOrWhiteSpace(ar) ? ar : en;

    public static string? PickOptional(string? en, string? ar)
    {
        var text = PanelLanguages.IsArabic && !string.IsNullOrWhiteSpace(ar) ? ar : en;
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    public static string OptionLabel(IEnumerable<ClinicalNoteFieldOptionResponse>? options, string? value)
    {
        var option = options?.FirstOrDefault(o => o.Value == value);
        return option == null ? value ?? string.Empty : Pick(option.LabelEn, option.LabelAr);
    }

    // The options of the field a region_tests field takes its groups from
    // (the body regions), e.g. to label each group of tests.
    public static IReadOnlyList<ClinicalNoteFieldOptionResponse> GroupSource(
        ClinicalNoteTemplateResponse? template, ClinicalNoteFieldResponse field) =>
        template?.Sections.SelectMany(s => s.Fields).FirstOrDefault(f => f.Key == field.GroupBy)?.Options ?? [];

    // Stored { key: value } entries (textgroup and region_tests), in the order of the
    // field's options, with the label of each. Entries with no value are left out.
    public static List<(ClinicalNoteFieldOptionResponse Option, string Value)> Entries(
        ClinicalNoteFieldResponse field, JsonElement value) =>
        value.ValueKind != JsonValueKind.Object
            ? []
            : (field.Options ?? [])
                .Select(o => (Option: o, Value: value.TryGetProperty(o.Value, out var v) ? AsString(v) : string.Empty))
                .Where(e => !string.IsNullOrWhiteSpace(e.Value))
                .ToList();

    public static bool IsEmpty(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => true,
        JsonValueKind.String => string.IsNullOrWhiteSpace(value.GetString()),
        JsonValueKind.Array => value.GetArrayLength() == 0,
        JsonValueKind.Object => !value.EnumerateObject().Any(),
        _ => false
    };

    // The stored value of one field, or default (Undefined) when absent.
    public static JsonElement ValueOf(JsonElement content, string key) =>
        content.ValueKind == JsonValueKind.Object && content.TryGetProperty(key, out var v) ? v : default;

    public static string AsString(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? string.Empty,
        JsonValueKind.Number => value.GetRawText(),
        _ => string.Empty
    };

    public static HashSet<string> AsSet(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).ToHashSet()
            : [];

    public static int? AsInt(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) ? n : null;

    // A VAS mark is stored as 0-100 mm; clinics read it as 0.0-10.0: 64 -> "6.4 / 10".
    // Forms with a whole-number scale (Step) have no decimal: 60 -> "6 / 10".
    public static string FormatVas(ClinicalNoteFieldResponse field, JsonElement value) =>
        AsInt(value) is { } mm
            ? (mm / 10m).ToString(field.Step == null ? "0.0" : "0", CultureInfo.InvariantCulture) + " / 10"
            : string.Empty;

    public static List<JsonElement> Rows(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.Object).ToList()
            : [];

    // "2026-12-10" -> "10/12/2026"; anything else is shown as stored.
    public static string FormatDate(string? isoDate) =>
        DateOnly.TryParseExact(isoDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            : isoDate ?? string.Empty;

    public static string TypeTitle(string noteType) =>
        noteType == ClinicalNoteTypes.InitialAssessment ? "Initial assessment" : "SOAP note";
}
