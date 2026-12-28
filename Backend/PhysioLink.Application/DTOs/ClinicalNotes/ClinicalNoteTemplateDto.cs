using PhysioLink.Application.ClinicalNotes.Templates;

namespace PhysioLink.Application.DTOs.ClinicalNotes
{
    // A clinical note template as the AdminPanel sees it, with English and Arabic
    // labels side by side so the panel can pick by UI culture.
    public class ClinicalNoteTemplateDto
    {
        public required string Key { get; set; }
        public int Version { get; set; }
        public required string NoteType { get; set; }
        public required string TitleEn { get; set; }
        public required string TitleAr { get; set; }
        public List<ClinicalNoteSectionDto> Sections { get; set; } = [];

        public static ClinicalNoteTemplateDto From(TemplateDefinition t) => new()
        {
            Key = t.Key,
            Version = t.Version,
            NoteType = t.NoteType.ToString(),
            TitleEn = t.TitleEn,
            TitleAr = t.TitleAr,
            Sections = t.Sections.Select(ClinicalNoteSectionDto.From).ToList()
        };
    }

    public class ClinicalNoteSectionDto
    {
        public required string Key { get; set; }
        public required string TitleEn { get; set; }
        public required string TitleAr { get; set; }
        public List<ClinicalNoteFieldDto> Fields { get; set; } = [];

        public static ClinicalNoteSectionDto From(Section s) => new()
        {
            Key = s.Key,
            TitleEn = s.TitleEn,
            TitleAr = s.TitleAr,
            Fields = s.Fields.Select(ClinicalNoteFieldDto.From).ToList()
        };
    }

    public class ClinicalNoteFieldDto
    {
        public required string Key { get; set; }
        public required string Type { get; set; }
        public required string LabelEn { get; set; }
        public required string LabelAr { get; set; }
        public string? HelpEn { get; set; }
        public string? HelpAr { get; set; }
        public bool RequiredToSign { get; set; }
        public bool CopyForward { get; set; }
        public List<ClinicalNoteFieldOptionDto>? Options { get; set; }
        public decimal? Min { get; set; }
        public decimal? Max { get; set; }
        public string? UnitEn { get; set; }
        public string? UnitAr { get; set; }

        // vas: mm between marks. Null = every mm.
        public int? Step { get; set; }

        // The effective limit: the field's own MaxLength or the type's default.
        public int? MaxLength { get; set; }

        public List<ClinicalNoteTableColumnDto>? Columns { get; set; }

        // region_tests: the key of the multiselect field whose choices pick the option groups.
        public string? GroupBy { get; set; }

        public static ClinicalNoteFieldDto From(Field f) => new()
        {
            Key = f.Key,
            Type = f.Type,
            LabelEn = f.LabelEn,
            LabelAr = f.LabelAr,
            HelpEn = f.HelpEn,
            HelpAr = f.HelpAr,
            RequiredToSign = f.RequiredToSign,
            CopyForward = f.CopyForward,
            Options = f.Options?.Select(ClinicalNoteFieldOptionDto.From).ToList(),
            Min = f.Min,
            Max = f.Max,
            UnitEn = f.UnitEn,
            UnitAr = f.UnitAr,
            Step = f.Step,
            MaxLength = f.MaxLength ?? f.Type switch
            {
                FieldTypes.Text => FieldLimits.TextMaxLength,
                FieldTypes.Textarea => FieldLimits.TextareaMaxLength,
                _ => null
            },
            Columns = f.Columns?.Select(ClinicalNoteTableColumnDto.From).ToList(),
            GroupBy = f.GroupBy
        };
    }

    public class ClinicalNoteFieldOptionDto
    {
        public required string Value { get; set; }
        public required string LabelEn { get; set; }
        public required string LabelAr { get; set; }

        // region_tests: the choice of the GroupBy field this option belongs to.
        public string? Group { get; set; }

        public static ClinicalNoteFieldOptionDto From(FieldOption o) => new()
        {
            Value = o.Value,
            LabelEn = o.LabelEn,
            LabelAr = o.LabelAr,
            Group = o.Group
        };
    }

    public class ClinicalNoteTableColumnDto
    {
        public required string Key { get; set; }
        public required string Type { get; set; }
        public required string LabelEn { get; set; }
        public required string LabelAr { get; set; }
        public List<ClinicalNoteFieldOptionDto>? Options { get; set; }
        public decimal? Min { get; set; }
        public decimal? Max { get; set; }
        public string? UnitEn { get; set; }
        public string? UnitAr { get; set; }
        public int? MaxLength { get; set; }

        public static ClinicalNoteTableColumnDto From(TableColumn c) => new()
        {
            Key = c.Key,
            Type = c.Type,
            LabelEn = c.LabelEn,
            LabelAr = c.LabelAr,
            Options = c.Options?.Select(ClinicalNoteFieldOptionDto.From).ToList(),
            Min = c.Min,
            Max = c.Max,
            UnitEn = c.UnitEn,
            UnitAr = c.UnitAr,
            MaxLength = c.MaxLength ?? (c.Type == TableColumnTypes.Text ? FieldLimits.TextMaxLength : null)
        };
    }
}
