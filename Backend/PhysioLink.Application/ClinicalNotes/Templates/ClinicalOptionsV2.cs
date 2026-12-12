using static PhysioLink.Application.ClinicalNotes.Templates.TemplateParts;

namespace PhysioLink.Application.ClinicalNotes.Templates
{
    // Option lists that differ from ClinicalOptionsV1, shared by the v2 templates.
    // Once published, do not change a value here: a later template version that needs
    // a different list gets its own copy.
    public static class ClinicalOptionsV2
    {
        // v1's list plus shockwave therapy.
        public static readonly IReadOnlyList<FieldOption> Interventions =
        [
            Opt("manual_therapy", "Manual therapy", "العلاج اليدوي"), // TODO(ar-review)
            Opt("therapeutic_exercise", "Therapeutic exercise", "التمارين العلاجية"), // TODO(ar-review)
            Opt("electrotherapy_tens", "Electrotherapy / TENS", "العلاج الكهربائي / TENS"), // TODO(ar-review)
            Opt("ultrasound", "Ultrasound", "الموجات فوق الصوتية"), // TODO(ar-review)
            Opt("shockwave", "Shockwave therapy", "العلاج بالموجات التصادمية"), // TODO(ar-review)
            Opt("heat", "Heat", "العلاج الحراري"), // TODO(ar-review)
            Opt("cold", "Cold", "العلاج بالتبريد"), // TODO(ar-review)
            Opt("dry_needling", "Dry needling", "الإبر الجافة"), // TODO(ar-review)
            Opt("taping", "Taping", "الشريط اللاصق العلاجي"), // TODO(ar-review)
            Opt("traction", "Traction", "الشد"), // TODO(ar-review)
            Opt("patient_education", "Patient education", "تثقيف المريض"), // TODO(ar-review)
            Opt("home_exercise_program", "Home exercise program", "برنامج التمارين المنزلية"), // TODO(ar-review)
            Opt("other", "Other", "أخرى"), // TODO(ar-review)
        ];
    }
}
