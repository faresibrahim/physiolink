using System.Globalization;
using System.Text;
using System.Text.Json;

namespace PhysioLink.Application.ClinicalNotes.Templates
{
    // Values copied out of note content onto columns of the note row.
    public sealed record PromotedValues(int? PainScore);

    // Checks note content ({ "fieldKey": value }) against the template version the
    // note was written with. Errors are keyed "section.field" (and
    // "section.field[row].column" for table cells), matching
    // ValidationProblemDetails.Errors.
    //
    // Clinical data rule: error messages never contain the submitted values.
    public static class ClinicalNoteContentValidator
    {
        // Unknown keys come from the request, so cap how much of one we echo back.
        private const int MaxEchoedKeyLength = 100;

        public static Dictionary<string, string[]> Validate(TemplateDefinition template, JsonElement content, bool forSigning)
        {
            var errors = new ErrorBag();

            if (content.ValueKind != JsonValueKind.Object)
            {
                errors.Add("content", "Content must be a JSON object.");
                return errors.ToDictionary();
            }

            if (Encoding.UTF8.GetByteCount(content.GetRawText()) > FieldLimits.MaxContentBytes)
            {
                errors.Add("content", $"Content must be at most {FieldLimits.MaxContentBytes / 1024} KB.");
                return errors.ToDictionary();
            }

            var fields = template.AllFields().ToDictionary(e => e.Field.Key);
            var seen = new HashSet<string>();

            foreach (var property in content.EnumerateObject())
            {
                var key = property.Name;
                if (!seen.Add(key))
                {
                    errors.Add(Truncate(key), "This field appears more than once.");
                    continue;
                }

                if (!fields.TryGetValue(key, out var entry))
                {
                    errors.Add(Truncate(key), "This field is not part of the form.");
                    continue;
                }

                // null means "cleared"; it's the same as leaving the field out.
                if (property.Value.ValueKind == JsonValueKind.Null)
                    continue;

                ValidateValue(entry.Field, property.Value, Path(entry.Section, entry.Field), errors);
            }

            // Drafts may be half-empty; required fields only matter when signing.
            if (forSigning)
            {
                foreach (var (section, field) in template.AllFields().Where(e => e.Field.RequiredToSign))
                {
                    if (!content.TryGetProperty(field.Key, out var value) || IsEmpty(value))
                        errors.Add(Path(section, field), "This field is required to sign the note.");
                }
            }

            return errors.ToDictionary();
        }

        // Reads the promoted values. Anything missing or invalid becomes null, so a
        // half-filled draft never fails on this.
        public static PromotedValues ExtractPromoted(TemplateDefinition template, JsonElement content)
        {
            int? painScore = null;

            if (content.ValueKind == JsonValueKind.Object)
            {
                var field = template.AllFields()
                    .Select(e => e.Field)
                    .FirstOrDefault(f => f.PromoteTo == PromoteTargets.PainScore);

                if (field != null &&
                    content.TryGetProperty(field.Key, out var value) &&
                    value.ValueKind == JsonValueKind.Number &&
                    value.TryGetInt32(out var score) &&
                    InRange(score, field.Min ?? FieldLimits.ScaleMin, field.Max ?? FieldLimits.ScaleMax))
                {
                    // PainScore is 0-10. A VAS mark is 0-100 mm, so 64 mm (6.4) -> 6.
                    painScore = field.Type == FieldTypes.Vas
                        ? (int)Math.Round(score / 10m, MidpointRounding.AwayFromZero)
                        : score;
                }
            }

            return new PromotedValues(painScore);
        }

        private static void ValidateValue(Field field, JsonElement value, string path, ErrorBag errors)
        {
            switch (field.Type)
            {
                case FieldTypes.Text:
                    ValidateString(value, field.MaxLength ?? FieldLimits.TextMaxLength, path, errors);
                    break;

                case FieldTypes.Textarea:
                    ValidateString(value, field.MaxLength ?? FieldLimits.TextareaMaxLength, path, errors);
                    break;

                case FieldTypes.Number:
                    ValidateNumber(value, field.Min, field.Max, path, errors);
                    break;

                case FieldTypes.Scale:
                case FieldTypes.Vas:
                    var min = field.Min ?? FieldLimits.ScaleMin;
                    var max = field.Max ?? FieldLimits.ScaleMax;
                    if (value.ValueKind != JsonValueKind.Number ||
                        !value.TryGetInt32(out var score) || !InRange(score, min, max))
                    {
                        errors.Add(path, $"Must be a whole number from {min:0} to {max:0}.");
                    }
                    else if (field.Step is { } step && score % step != 0)
                    {
                        errors.Add(path, $"Must be a multiple of {step}.");
                    }
                    break;

                case FieldTypes.Select:
                    ValidateOption(value, field.Options!, path, errors);
                    break;

                case FieldTypes.MultiSelect:
                case FieldTypes.Checklist:
                case FieldTypes.BodyMap:
                    ValidateOptionList(value, field.Options!, path, errors);
                    break;

                case FieldTypes.Date:
                    ValidateDate(value, path, errors);
                    break;

                case FieldTypes.Table:
                    ValidateTable(value, field.Columns!, path, errors);
                    break;

                case FieldTypes.TextGroup:
                    ValidateTextGroup(value, field, path, errors);
                    break;

                case FieldTypes.RegionTests:
                    ValidateRegionTests(value, field.Options!, path, errors);
                    break;

                case FieldTypes.HomeExercises:
                    ValidateHomeExercises(value, path, errors);
                    break;
            }
        }

        // { partValue: text }: every key is one of the parts.
        private static void ValidateTextGroup(JsonElement value, Field field, string path, ErrorBag errors)
        {
            if (value.ValueKind != JsonValueKind.Object)
            {
                errors.Add(path, "Must be an object of texts.");
                return;
            }

            var maxLength = field.MaxLength ?? FieldLimits.TextareaMaxLength;
            var seen = new HashSet<string>();
            foreach (var part in value.EnumerateObject())
            {
                var partPath = $"{path}.{Truncate(part.Name)}";
                if (!seen.Add(part.Name) || !field.Options!.Any(o => o.Value == part.Name))
                {
                    errors.Add(partPath, "This part is not part of the field.");
                    continue;
                }

                if (part.Value.ValueKind != JsonValueKind.Null)
                    ValidateString(part.Value, maxLength, partPath, errors);
            }
        }

        // { testValue: "positive" | "negative" | "equivocal" }: every key is one of the tests.
        private static void ValidateRegionTests(JsonElement value, IReadOnlyList<FieldOption> tests, string path, ErrorBag errors)
        {
            if (value.ValueKind != JsonValueKind.Object)
            {
                errors.Add(path, "Must be an object of test results.");
                return;
            }

            var seen = new HashSet<string>();
            foreach (var test in value.EnumerateObject())
            {
                var testPath = $"{path}.{Truncate(test.Name)}";
                if (!seen.Add(test.Name) || !tests.Any(o => o.Value == test.Name))
                {
                    errors.Add(testPath, "This test is not part of the field.");
                    continue;
                }

                if (test.Value.ValueKind == JsonValueKind.Null)
                    continue;

                if (test.Value.ValueKind != JsonValueKind.String ||
                    !RegionTestResults.All.Contains(test.Value.GetString()!))
                {
                    errors.Add(testPath, "Must be positive, negative or equivocal.");
                }
            }
        }

        // The server writes this list itself (ClinicalNoteService), so only its shape is
        // checked: a short list of objects.
        private static void ValidateHomeExercises(JsonElement value, string path, ErrorBag errors)
        {
            if (value.ValueKind != JsonValueKind.Array)
            {
                errors.Add(path, "Must be a list of exercises.");
                return;
            }

            if (value.GetArrayLength() > FieldLimits.TableMaxRows)
                errors.Add(path, $"Must have at most {FieldLimits.TableMaxRows} rows.");
            else if (value.EnumerateArray().Any(row => row.ValueKind != JsonValueKind.Object))
                errors.Add(path, "Each row must be an object.");
        }

        private static void ValidateString(JsonElement value, int maxLength, string path, ErrorBag errors)
        {
            if (value.ValueKind != JsonValueKind.String)
                errors.Add(path, "Must be text.");
            else if (value.GetString()!.Length > maxLength)
                errors.Add(path, $"Must be at most {maxLength} characters.");
        }

        private static void ValidateNumber(JsonElement value, decimal? min, decimal? max, string path, ErrorBag errors)
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var number))
            {
                errors.Add(path, "Must be a number.");
                return;
            }

            if ((min is { } lo && number < lo) || (max is { } hi && number > hi))
                errors.Add(path, RangeMessage(min, max));
        }

        private static void ValidateOption(JsonElement value, IReadOnlyList<FieldOption> options, string path, ErrorBag errors)
        {
            if (value.ValueKind != JsonValueKind.String)
                errors.Add(path, "Must be one of the listed options.");
            else if (!options.Any(o => o.Value == value.GetString()))
                errors.Add(path, "Must be one of the listed options.");
        }

        private static void ValidateOptionList(JsonElement value, IReadOnlyList<FieldOption> options, string path, ErrorBag errors)
        {
            if (value.ValueKind != JsonValueKind.Array)
            {
                errors.Add(path, "Must be a list of options.");
                return;
            }

            var chosen = new HashSet<string>();
            foreach (var item in value.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String || !options.Any(o => o.Value == item.GetString()))
                {
                    errors.Add(path, "Every choice must be one of the listed options.");
                    return;
                }

                if (!chosen.Add(item.GetString()!))
                {
                    errors.Add(path, "An option is chosen more than once.");
                    return;
                }
            }
        }

        private static void ValidateDate(JsonElement value, string path, ErrorBag errors)
        {
            if (value.ValueKind != JsonValueKind.String ||
                !DateOnly.TryParseExact(value.GetString(), FieldLimits.DateFormat,
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                errors.Add(path, $"Must be a date ({FieldLimits.DateFormat}).");
            }
        }

        private static void ValidateTable(JsonElement value, IReadOnlyList<TableColumn> columns, string path, ErrorBag errors)
        {
            if (value.ValueKind != JsonValueKind.Array)
            {
                errors.Add(path, "Must be a list of rows.");
                return;
            }

            if (value.GetArrayLength() > FieldLimits.TableMaxRows)
            {
                errors.Add(path, $"Must have at most {FieldLimits.TableMaxRows} rows.");
                return;
            }

            var columnsByKey = columns.ToDictionary(c => c.Key);
            var rowIndex = 0;
            foreach (var row in value.EnumerateArray())
            {
                var rowPath = $"{path}[{rowIndex}]";
                rowIndex++;

                if (row.ValueKind != JsonValueKind.Object)
                {
                    errors.Add(rowPath, "Each row must be an object.");
                    continue;
                }

                var seen = new HashSet<string>();
                foreach (var cell in row.EnumerateObject())
                {
                    if (!seen.Add(cell.Name) || !columnsByKey.TryGetValue(cell.Name, out var column))
                    {
                        errors.Add($"{rowPath}.{Truncate(cell.Name)}", "This column is not part of the table.");
                        continue;
                    }

                    if (cell.Value.ValueKind == JsonValueKind.Null)
                        continue;

                    ValidateCell(column, cell.Value, $"{rowPath}.{column.Key}", errors);
                }
            }
        }

        private static void ValidateCell(TableColumn column, JsonElement value, string path, ErrorBag errors)
        {
            switch (column.Type)
            {
                case TableColumnTypes.Text:
                    ValidateString(value, column.MaxLength ?? FieldLimits.TextMaxLength, path, errors);
                    break;
                case TableColumnTypes.Number:
                    ValidateNumber(value, column.Min, column.Max, path, errors);
                    break;
                case TableColumnTypes.Select:
                    ValidateOption(value, column.Options!, path, errors);
                    break;
                case TableColumnTypes.Date:
                    ValidateDate(value, path, errors);
                    break;
            }
        }

        private static bool IsEmpty(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => true,
            JsonValueKind.String => string.IsNullOrWhiteSpace(value.GetString()),
            JsonValueKind.Array => value.GetArrayLength() == 0,
            JsonValueKind.Object => !value.EnumerateObject().Any(),
            _ => false
        };

        private static bool InRange(int value, decimal min, decimal max) => value >= min && value <= max;

        private static string RangeMessage(decimal? min, decimal? max) => (min, max) switch
        {
            ({ } lo, { } hi) => $"Must be between {lo:0.##} and {hi:0.##}.",
            ({ } lo, null) => $"Must be at least {lo:0.##}.",
            (null, { } hi) => $"Must be at most {hi:0.##}.",
            _ => "Out of range."
        };

        private static string Path(Section section, Field field) => $"{section.Key}.{field.Key}";

        private static string Truncate(string key) =>
            key.Length <= MaxEchoedKeyLength ? key : key[..MaxEchoedKeyLength];

        // Collects several messages per key, in the shape ValidationProblemDetails wants.
        private sealed class ErrorBag
        {
            private readonly Dictionary<string, List<string>> _errors = new();

            public void Add(string key, string message)
            {
                if (!_errors.TryGetValue(key, out var list))
                    _errors[key] = list = [];
                list.Add(message);
            }

            public Dictionary<string, string[]> ToDictionary() =>
                _errors.ToDictionary(e => e.Key, e => e.Value.ToArray());
        }
    }
}
