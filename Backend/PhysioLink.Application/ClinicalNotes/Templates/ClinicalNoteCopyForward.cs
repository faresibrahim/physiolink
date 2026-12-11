using System.Text.Json;

namespace PhysioLink.Application.ClinicalNotes.Templates
{
    // "Start from previous note": builds the starting content of a new note from an
    // earlier one.
    //
    // Rules:
    // - Only fields marked CopyForward in the NEW note's template are copied.
    // - A field is copied only if the source note's template has a field with the
    //   same key and the same type.
    // - Option values that the new template no longer offers are dropped, and a value
    //   that still doesn't validate against the new template is skipped, so the new
    //   draft always passes draft validation.
    // Everything else starts empty.
    public static class ClinicalNoteCopyForward
    {
        public static string BuildContent(TemplateDefinition source, JsonElement sourceContent, TemplateDefinition target)
        {
            if (sourceContent.ValueKind != JsonValueKind.Object)
                return "{}";

            var sourceFields = source.AllFields().Select(e => e.Field).ToDictionary(f => f.Key);
            var copied = new Dictionary<string, JsonElement>();

            foreach (var field in target.AllFields().Select(e => e.Field).Where(f => f.CopyForward))
            {
                if (!sourceFields.TryGetValue(field.Key, out var sourceField) || sourceField.Type != field.Type)
                    continue;
                if (!sourceContent.TryGetProperty(field.Key, out var value) || IsEmpty(value))
                    continue;

                if (value.ValueKind == JsonValueKind.Array && FieldTypes.HasOptions(field.Type))
                {
                    value = KeepKnownOptions(value, field);
                    if (IsEmpty(value)) continue;
                }

                var single = ToElement(new Dictionary<string, JsonElement> { [field.Key] = value });
                if (ClinicalNoteContentValidator.Validate(target, single, forSigning: false).Count == 0)
                    copied[field.Key] = value;
            }

            return copied.Count == 0 ? "{}" : JsonSerializer.Serialize(copied);
        }

        private static JsonElement KeepKnownOptions(JsonElement array, Field field)
        {
            var allowed = (field.Options ?? []).Select(o => o.Value).ToHashSet();
            var kept = array.EnumerateArray()
                .Where(v => v.ValueKind == JsonValueKind.String && allowed.Contains(v.GetString()!))
                .Select(v => v.GetString()!)
                .Distinct()
                .ToList();
            return JsonSerializer.SerializeToElement(kept);
        }

        private static JsonElement ToElement(Dictionary<string, JsonElement> values) =>
            JsonSerializer.SerializeToElement(values);

        private static bool IsEmpty(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => true,
            JsonValueKind.String => string.IsNullOrWhiteSpace(value.GetString()),
            JsonValueKind.Array => value.GetArrayLength() == 0,
            JsonValueKind.Object => !value.EnumerateObject().Any(),
            _ => false
        };
    }
}
