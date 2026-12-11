using static PhysioLink.Application.ClinicalNotes.Templates.TemplateParts;

namespace PhysioLink.Application.ClinicalNotes.Templates
{
    // Option lists and table columns shared by the v1 templates. These are part of
    // published templates: do not change a value here. A later template version
    // that needs a different list gets its own copy (e.g. ClinicalOptionsV2).
    public static class ClinicalOptionsV1
    {
        public static readonly IReadOnlyList<FieldOption> LeftRight =
        [
            Opt("left", "Left", "أيسر"), // TODO(ar-review)
            Opt("right", "Right", "أيمن"), // TODO(ar-review)
        ];

        public static readonly IReadOnlyList<FieldOption> Interventions =
        [
            Opt("manual_therapy", "Manual therapy", "العلاج اليدوي"), // TODO(ar-review)
            Opt("therapeutic_exercise", "Therapeutic exercise", "التمارين العلاجية"), // TODO(ar-review)
            Opt("electrotherapy_tens", "Electrotherapy / TENS", "العلاج الكهربائي / TENS"), // TODO(ar-review)
            Opt("ultrasound", "Ultrasound", "الموجات فوق الصوتية"), // TODO(ar-review)
            Opt("heat", "Heat", "العلاج الحراري"), // TODO(ar-review)
            Opt("cold", "Cold", "العلاج بالتبريد"), // TODO(ar-review)
            Opt("dry_needling", "Dry needling", "الإبر الجافة"), // TODO(ar-review)
            Opt("taping", "Taping", "الشريط اللاصق العلاجي"), // TODO(ar-review)
            Opt("traction", "Traction", "الشد"), // TODO(ar-review)
            Opt("patient_education", "Patient education", "تثقيف المريض"), // TODO(ar-review)
            Opt("home_exercise_program", "Home exercise program", "برنامج التمارين المنزلية"), // TODO(ar-review)
            Opt("other", "Other", "أخرى"), // TODO(ar-review)
        ];

        // Range of motion: used by the assessment's ROM table and the SOAP note's
        // measurements table.
        public static readonly IReadOnlyList<TableColumn> RomColumns =
        [
            new()
            {
                Key = "joint", Type = TableColumnTypes.Text,
                LabelEn = "Joint",
                LabelAr = "المفصل", // TODO(ar-review)
            },
            new()
            {
                Key = "movement", Type = TableColumnTypes.Text,
                LabelEn = "Movement",
                LabelAr = "الحركة", // TODO(ar-review)
            },
            new()
            {
                Key = "side", Type = TableColumnTypes.Select, Options = LeftRight,
                LabelEn = "Side",
                LabelAr = "الجهة", // TODO(ar-review)
            },
            new()
            {
                Key = "active_deg", Type = TableColumnTypes.Number, Min = 0, Max = 360, UnitEn = "°", UnitAr = "°",
                LabelEn = "Active",
                LabelAr = "نشط", // TODO(ar-review)
            },
            new()
            {
                Key = "passive_deg", Type = TableColumnTypes.Number, Min = 0, Max = 360, UnitEn = "°", UnitAr = "°",
                LabelEn = "Passive",
                LabelAr = "سلبي", // TODO(ar-review)
            },
            new()
            {
                Key = "end_feel_notes", Type = TableColumnTypes.Text,
                LabelEn = "End-feel / notes",
                LabelAr = "الإحساس النهائي / ملاحظات", // TODO(ar-review)
            },
        ];
    }
}
