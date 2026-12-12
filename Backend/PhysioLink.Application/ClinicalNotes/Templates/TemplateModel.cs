using PhysioLink.Domain.Enums;

namespace PhysioLink.Application.ClinicalNotes.Templates
{
    // A clinical note form, defined in code. The AdminPanel renders the form from
    // this, and note content is stored as { "fieldKey": value }. A note keeps the
    // Key + Version it was written with, so a published version must never be
    // edited in place: add a new version (a new file) instead.
    public sealed record TemplateDefinition
    {
        public required string Key { get; init; }
        public required int Version { get; init; }
        public required ClinicalNoteType NoteType { get; init; }
        public required string TitleEn { get; init; }
        public required string TitleAr { get; init; }
        public required IReadOnlyList<Section> Sections { get; init; }

        // Every field with its section. Field keys are unique across the whole
        // template (content is a flat object), so a key alone finds a field.
        public IEnumerable<(Section Section, Field Field)> AllFields() =>
            Sections.SelectMany(s => s.Fields.Select(f => (s, f)));
    }

    // A group of fields shown as one card: S / O / A / P, or a sub-section.
    public sealed record Section
    {
        public required string Key { get; init; }
        public required string TitleEn { get; init; }
        public required string TitleAr { get; init; }
        public required IReadOnlyList<Field> Fields { get; init; }
    }

    public sealed record Field
    {
        public required string Key { get; init; }

        // One of FieldTypes.
        public required string Type { get; init; }

        public required string LabelEn { get; init; }
        public required string LabelAr { get; init; }
        public string? HelpEn { get; init; }
        public string? HelpAr { get; init; }

        // Checked only when signing, never when saving a draft.
        public bool RequiredToSign { get; init; }

        // Copied into a new note started "from previous note".
        public bool CopyForward { get; init; }

        // select / multiselect / checklist.
        public IReadOnlyList<FieldOption>? Options { get; init; }

        // number / scale / vas.
        public decimal? Min { get; init; }
        public decimal? Max { get; init; }
        public string? UnitEn { get; init; }
        public string? UnitAr { get; init; }

        // text / textarea. Null = the type's default (FieldLimits).
        public int? MaxLength { get; init; }

        // table.
        public IReadOnlyList<TableColumn>? Columns { get; init; }

        // Copies this field's value to a column on the note (PromoteTargets).
        public string? PromoteTo { get; init; }
    }

    // Content stores Value, never the label, so labels can be reworded safely.
    public sealed record FieldOption
    {
        public required string Value { get; init; }
        public required string LabelEn { get; init; }
        public required string LabelAr { get; init; }
    }

    public sealed record TableColumn
    {
        public required string Key { get; init; }

        // One of TableColumnTypes.
        public required string Type { get; init; }

        public required string LabelEn { get; init; }
        public required string LabelAr { get; init; }
        public IReadOnlyList<FieldOption>? Options { get; init; }
        public decimal? Min { get; init; }
        public decimal? Max { get; init; }
        public string? UnitEn { get; init; }
        public string? UnitAr { get; init; }
        public int? MaxLength { get; init; }
    }

    public static class FieldTypes
    {
        public const string Text = "text";
        public const string Textarea = "textarea";
        public const string Number = "number";
        public const string Scale = "scale";

        // Visual analogue scale: a mark on an unnumbered line between two anchors,
        // stored as whole millimetres of the standard 100 mm line (0-100).
        public const string Vas = "vas";

        public const string Select = "select";
        public const string MultiSelect = "multiselect";
        public const string Checklist = "checklist";
        public const string Date = "date";
        public const string Table = "table";

        public static readonly IReadOnlySet<string> All = new HashSet<string>
        {
            Text, Textarea, Number, Scale, Vas, Select, MultiSelect, Checklist, Date, Table
        };

        public static bool HasOptions(string type) =>
            type is Select or MultiSelect or Checklist;
    }

    // Column types inside a table field. "date" is an addition to the plan's
    // text / number / select, for goal target dates.
    public static class TableColumnTypes
    {
        public const string Text = "text";
        public const string Number = "number";
        public const string Select = "select";
        public const string Date = "date";

        public static readonly IReadOnlySet<string> All = new HashSet<string>
        {
            Text, Number, Select, Date
        };
    }

    public static class PromoteTargets
    {
        public const string PainScore = "PainScore";

        public static readonly IReadOnlySet<string> All = new HashSet<string> { PainScore };
    }

    public static class FieldLimits
    {
        public const int TextMaxLength = 300;
        public const int TextareaMaxLength = 4000;
        public const int TableMaxRows = 50;
        public const int MaxContentBytes = 256 * 1024;
        public const int ScaleMin = 0;
        public const int ScaleMax = 10;
        public const int VasMin = 0;
        public const int VasMax = 100;
        public const string DateFormat = "yyyy-MM-dd";
    }

    // Short constructors for options, so a template reads as a list of fields.
    internal static class TemplateParts
    {
        public static FieldOption Opt(string value, string labelEn, string labelAr) =>
            new() { Value = value, LabelEn = labelEn, LabelAr = labelAr };
    }
}
