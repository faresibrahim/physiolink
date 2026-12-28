using System.Text.RegularExpressions;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Enums;

namespace PhysioLink.Application.ClinicalNotes.Templates
{
    public sealed partial class ClinicalNoteTemplateRegistry : IClinicalNoteTemplateRegistry
    {
        // Every published template version. Add new versions here; never remove one
        // that notes may have been written with.
        public static IReadOnlyList<TemplateDefinition> PublishedTemplates =>
        [
            InitialAssessmentV1.Definition,
            InitialAssessmentV2.Definition,
            InitialAssessmentV3.Definition,
            InitialAssessmentV4.Definition,
            InitialAssessmentV5.Definition,
            SoapNoteV1.Definition,
            SoapNoteV2.Definition,
            SoapNoteV3.Definition,
            SoapNoteV4.Definition,
        ];

        private const int MaxTemplateKeyLength = 50;

        private readonly Dictionary<(string Key, int Version), TemplateDefinition> _byKeyAndVersion;
        private readonly Dictionary<string, TemplateDefinition> _latestByKey;

        // Checks every definition and throws if any is broken, so a bad template edit
        // stops the API at startup instead of failing on a therapist's first save.
        public ClinicalNoteTemplateRegistry(IEnumerable<TemplateDefinition> templates)
        {
            var list = templates.ToList();
            var problems = Check(list);
            if (problems.Count > 0)
            {
                throw new InvalidOperationException(
                    "Clinical note templates failed their startup check:" + Environment.NewLine +
                    string.Join(Environment.NewLine, problems.Select(p => " - " + p)));
            }

            _byKeyAndVersion = list.ToDictionary(t => (t.Key, t.Version));
            _latestByKey = list
                .GroupBy(t => t.Key)
                .ToDictionary(g => g.Key, g => g.MaxBy(t => t.Version)!);
        }

        public static ClinicalNoteTemplateRegistry CreateDefault() => new(PublishedTemplates);

        public TemplateDefinition? GetLatest(string key) =>
            _latestByKey.GetValueOrDefault(key);

        public TemplateDefinition? Get(string key, int version) =>
            _byKeyAndVersion.GetValueOrDefault((key, version));

        public TemplateDefinition? GetLatestForNoteType(ClinicalNoteType noteType) =>
            _latestByKey.Values.FirstOrDefault(t => t.NoteType == noteType);

        public IReadOnlyList<TemplateDefinition> GetAllLatest() =>
            _latestByKey.Values.OrderBy(t => t.NoteType).ToList();

        // Returns every problem found, so one startup failure lists them all.
        public static List<string> Check(IReadOnlyList<TemplateDefinition> templates)
        {
            var problems = new List<string>();

            foreach (var dup in templates.GroupBy(t => (t.Key, t.Version)).Where(g => g.Count() > 1))
                problems.Add($"{dup.Key.Key} v{dup.Key.Version} is defined more than once.");

            foreach (var group in templates.GroupBy(t => t.Key))
            {
                if (group.Select(t => t.NoteType).Distinct().Count() > 1)
                    problems.Add($"{group.Key}: all versions of a template must have the same note type.");
            }

            foreach (var group in templates.GroupBy(t => t.NoteType))
            {
                if (group.Select(t => t.Key).Distinct().Count() > 1)
                    problems.Add($"Note type {group.Key} has more than one template key.");
            }

            foreach (var template in templates)
                CheckTemplate(template, problems);

            return problems;
        }

        private static void CheckTemplate(TemplateDefinition t, List<string> problems)
        {
            var name = $"{t.Key} v{t.Version}";

            if (!IsSnakeCase(t.Key) || t.Key.Length > MaxTemplateKeyLength)
                problems.Add($"{name}: template key must be snake_case and at most {MaxTemplateKeyLength} characters.");
            if (t.Version < 1)
                problems.Add($"{name}: version must be 1 or higher.");
            if (!Enum.IsDefined(t.NoteType))
                problems.Add($"{name}: unknown note type.");
            CheckLabels(name, t.TitleEn, t.TitleAr, problems);

            if (t.Sections.Count == 0)
                problems.Add($"{name}: has no sections.");

            var sectionKeys = new HashSet<string>();
            var fieldKeys = new HashSet<string>();
            var promoteTargets = new HashSet<string>();

            foreach (var section in t.Sections)
            {
                var sectionName = $"{name} section '{section.Key}'";
                if (!IsSnakeCase(section.Key))
                    problems.Add($"{sectionName}: key must be snake_case.");
                if (!sectionKeys.Add(section.Key))
                    problems.Add($"{sectionName}: section key is used more than once.");
                CheckLabels(sectionName, section.TitleEn, section.TitleAr, problems);
                if (section.Fields.Count == 0)
                    problems.Add($"{sectionName}: has no fields.");

                foreach (var field in section.Fields)
                {
                    var fieldName = $"{name} field '{section.Key}.{field.Key}'";
                    if (!IsSnakeCase(field.Key))
                        problems.Add($"{fieldName}: key must be snake_case.");
                    // Content is a flat { fieldKey: value } object, so keys must be
                    // unique across the whole template, not just within a section.
                    if (!fieldKeys.Add(field.Key))
                        problems.Add($"{fieldName}: field key is used more than once in the template.");
                    CheckField(fieldName, field, problems);

                    if (field.PromoteTo != null && !promoteTargets.Add(field.PromoteTo))
                        problems.Add($"{fieldName}: more than one field promotes to {field.PromoteTo}.");
                }
            }

            foreach (var (section, field) in t.AllFields())
                CheckFieldLinks(t, $"{name} field '{section.Key}.{field.Key}'", field, problems);
        }

        // Rules that need the rest of the template: where region_tests get their groups
        // from, and what the server-filled field may not be.
        private static void CheckFieldLinks(TemplateDefinition t, string fieldName, Field field, List<string> problems)
        {
            if (field.Type == FieldTypes.RegionTests)
            {
                var source = t.AllFields().Select(e => e.Field).FirstOrDefault(f => f.Key == field.GroupBy);
                if (source is not { Type: FieldTypes.MultiSelect })
                {
                    problems.Add($"{fieldName}: GroupBy must be the key of a multiselect field in the same template.");
                    return;
                }

                var groups = (source.Options ?? []).Select(o => o.Value).ToHashSet();
                foreach (var option in field.Options ?? [])
                {
                    if (option.Group == null || !groups.Contains(option.Group))
                        problems.Add($"{fieldName}: option '{option.Value}' needs a Group that is a choice of '{field.GroupBy}'.");
                }
            }
            else
            {
                if (field.GroupBy != null)
                    problems.Add($"{fieldName}: only region_tests fields have GroupBy.");
                if (field.Options?.Any(o => o.Group != null) == true)
                    problems.Add($"{fieldName}: only region_tests options have a Group.");
            }

            if (field.Type == FieldTypes.HomeExercises && (field.RequiredToSign || field.CopyForward))
                problems.Add($"{fieldName}: a field the server fills in cannot be required to sign or copied forward.");
        }

        private static void CheckField(string fieldName, Field field, List<string> problems)
        {
            CheckLabels(fieldName, field.LabelEn, field.LabelAr, problems);

            if (!FieldTypes.All.Contains(field.Type))
            {
                problems.Add($"{fieldName}: unknown field type '{field.Type}'.");
                return;
            }

            if (FieldTypes.HasOptions(field.Type))
                CheckOptions(fieldName, field.Options, problems);
            else if (field.Options != null)
                problems.Add($"{fieldName}: only select, multiselect and checklist fields have options.");

            if (field.Type == FieldTypes.Table)
            {
                if (field.Columns == null || field.Columns.Count == 0)
                    problems.Add($"{fieldName}: table fields need columns.");
                else
                    CheckColumns(fieldName, field.Columns, problems);
            }
            else if (field.Columns != null)
            {
                problems.Add($"{fieldName}: only table fields have columns.");
            }

            if (field.Type == FieldTypes.Scale)
            {
                if (field.Min is not { } min || field.Max is not { } max ||
                    min < FieldLimits.ScaleMin || max > FieldLimits.ScaleMax || min >= max ||
                    min != decimal.Truncate(min) || max != decimal.Truncate(max))
                {
                    problems.Add($"{fieldName}: scale fields need whole-number Min and Max within {FieldLimits.ScaleMin}–{FieldLimits.ScaleMax}.");
                }
            }

            if (field.Type == FieldTypes.Vas &&
                (field.Min != FieldLimits.VasMin || field.Max != FieldLimits.VasMax))
            {
                problems.Add($"{fieldName}: vas fields run from {FieldLimits.VasMin} to {FieldLimits.VasMax}.");
            }

            if (field.Step != null && (field.Type != FieldTypes.Vas || field.Step != FieldLimits.VasWholeStep))
                problems.Add($"{fieldName}: Step applies only to vas fields and must be {FieldLimits.VasWholeStep}.");

            if (field.Min is { } lo && field.Max is { } hi && lo > hi)
                problems.Add($"{fieldName}: Min is greater than Max.");

            if (field.MaxLength is { } maxLength &&
                (field.Type is not (FieldTypes.Text or FieldTypes.Textarea) || maxLength < 1))
            {
                problems.Add($"{fieldName}: MaxLength applies only to text and textarea fields and must be positive.");
            }

            if (field.PromoteTo != null)
            {
                if (!PromoteTargets.All.Contains(field.PromoteTo))
                    problems.Add($"{fieldName}: unknown promote target '{field.PromoteTo}'.");
                else if (field.PromoteTo == PromoteTargets.PainScore && field.Type is not (FieldTypes.Scale or FieldTypes.Vas))
                    problems.Add($"{fieldName}: only a scale or vas field can promote to PainScore.");
            }
        }

        private static void CheckColumns(string fieldName, IReadOnlyList<TableColumn> columns, List<string> problems)
        {
            var keys = new HashSet<string>();
            foreach (var column in columns)
            {
                var columnName = $"{fieldName} column '{column.Key}'";
                if (!IsSnakeCase(column.Key))
                    problems.Add($"{columnName}: key must be snake_case.");
                if (!keys.Add(column.Key))
                    problems.Add($"{columnName}: column key is used more than once.");
                CheckLabels(columnName, column.LabelEn, column.LabelAr, problems);

                if (!TableColumnTypes.All.Contains(column.Type))
                    problems.Add($"{columnName}: unknown column type '{column.Type}'.");
                else if (column.Type == TableColumnTypes.Select)
                    CheckOptions(columnName, column.Options, problems);
                else if (column.Options != null)
                    problems.Add($"{columnName}: only select columns have options.");

                if (column.Min is { } lo && column.Max is { } hi && lo > hi)
                    problems.Add($"{columnName}: Min is greater than Max.");
            }
        }

        private static void CheckOptions(string name, IReadOnlyList<FieldOption>? options, List<string> problems)
        {
            if (options == null || options.Count == 0)
            {
                problems.Add($"{name}: needs at least one option.");
                return;
            }

            var values = new HashSet<string>();
            foreach (var option in options)
            {
                if (string.IsNullOrWhiteSpace(option.Value))
                    problems.Add($"{name}: an option has an empty value.");
                else if (!values.Add(option.Value))
                    problems.Add($"{name}: option value '{option.Value}' is used more than once.");
                CheckLabels($"{name} option '{option.Value}'", option.LabelEn, option.LabelAr, problems);
            }
        }

        private static void CheckLabels(string name, string en, string ar, List<string> problems)
        {
            if (string.IsNullOrWhiteSpace(en) || string.IsNullOrWhiteSpace(ar))
                problems.Add($"{name}: needs both an English and an Arabic label.");
        }

        private static bool IsSnakeCase(string key) => SnakeCase().IsMatch(key);

        [GeneratedRegex("^[a-z][a-z0-9_]*$")]
        private static partial Regex SnakeCase();
    }
}
