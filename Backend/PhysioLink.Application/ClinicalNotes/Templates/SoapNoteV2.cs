using PhysioLink.Domain.Enums;
using static PhysioLink.Application.ClinicalNotes.Templates.TemplateParts;

namespace PhysioLink.Application.ClinicalNotes.Templates
{
    // soap_note v2, the daily treatment note: pain today is rated on the visual
    // analogue scale (VAS), as in initial_assessment v2, instead of v1's 0-10 scale.
    // Interventions add shockwave therapy. Everything else is as in v1. Once a note has
    // been saved against this version, do not edit it in place: copy this file to
    // SoapNoteV3 and change the copy.
    // Arabic labels are drafts and must be reviewed by a physiotherapist partner
    // before the pilot (search for TODO(ar-review)).
    public static class SoapNoteV2
    {
        public const string Key = "soap_note";
        public const int Version = 2;

        public static readonly TemplateDefinition Definition = new()
        {
            Key = Key,
            Version = Version,
            NoteType = ClinicalNoteType.SoapNote,
            TitleEn = "SOAP note",
            TitleAr = "ملاحظة الجلسة (SOAP)", // TODO(ar-review)
            Sections =
            [
                new()
                {
                    Key = "subjective",
                    TitleEn = "Subjective",
                    TitleAr = "المعلومات الذاتية", // TODO(ar-review)
                    Fields =
                    [
                        new()
                        {
                            Key = "patient_report", Type = FieldTypes.Textarea, RequiredToSign = true,
                            LabelEn = "Patient report",
                            LabelAr = "إفادة المريض", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "pain_vas", Type = FieldTypes.Vas, PromoteTo = PromoteTargets.PainScore,
                            Min = FieldLimits.VasMin, Max = FieldLimits.VasMax,
                            LabelEn = "Pain today (VAS)",
                            LabelAr = "شدة الألم اليوم (VAS)", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "changes_since_last_visit", Type = FieldTypes.Textarea,
                            LabelEn = "Changes since last visit",
                            LabelAr = "التغيّرات منذ الزيارة السابقة", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "hep_adherence", Type = FieldTypes.Select,
                            LabelEn = "Home exercise adherence",
                            LabelAr = "الالتزام بالتمارين المنزلية", // TODO(ar-review)
                            Options =
                            [
                                Opt("full", "Full", "كامل"), // TODO(ar-review)
                                Opt("partial", "Partial", "جزئي"), // TODO(ar-review)
                                Opt("none", "None", "لا يوجد"), // TODO(ar-review)
                                Opt("na", "N/A", "لا ينطبق"), // TODO(ar-review)
                            ],
                        },
                    ],
                },
                new()
                {
                    Key = "objective",
                    TitleEn = "Objective",
                    TitleAr = "الفحص الموضوعي", // TODO(ar-review)
                    Fields =
                    [
                        new()
                        {
                            Key = "interventions_provided", Type = FieldTypes.MultiSelect, CopyForward = true,
                            Options = ClinicalOptionsV2.Interventions,
                            LabelEn = "Interventions provided",
                            LabelAr = "التدخلات العلاجية المقدَّمة", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "treatment_details", Type = FieldTypes.Textarea, CopyForward = true,
                            LabelEn = "Treatment details",
                            LabelAr = "تفاصيل العلاج", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "measurements", Type = FieldTypes.Table, Columns = ClinicalOptionsV1.RomColumns,
                            LabelEn = "Measurements",
                            LabelAr = "القياسات", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "response_to_treatment", Type = FieldTypes.Textarea,
                            LabelEn = "Response to treatment",
                            LabelAr = "الاستجابة للعلاج", // TODO(ar-review)
                        },
                    ],
                },
                new()
                {
                    Key = "assessment",
                    TitleEn = "Assessment",
                    TitleAr = "التقييم", // TODO(ar-review)
                    Fields =
                    [
                        new()
                        {
                            Key = "progress_toward_goals", Type = FieldTypes.Select,
                            LabelEn = "Progress toward goals",
                            LabelAr = "التقدّم نحو الأهداف", // TODO(ar-review)
                            Options =
                            [
                                Opt("improving", "Improving", "تحسّن"), // TODO(ar-review)
                                Opt("no_change", "No change", "لا تغيير"), // TODO(ar-review)
                                Opt("worse", "Worse", "تراجع"), // TODO(ar-review)
                            ],
                        },
                        new()
                        {
                            Key = "assessment", Type = FieldTypes.Textarea, RequiredToSign = true,
                            LabelEn = "Assessment",
                            LabelAr = "التقييم", // TODO(ar-review)
                        },
                    ],
                },
                new()
                {
                    Key = "plan",
                    TitleEn = "Plan",
                    TitleAr = "الخطة العلاجية", // TODO(ar-review)
                    Fields =
                    [
                        new()
                        {
                            Key = "next_session_plan", Type = FieldTypes.Textarea, RequiredToSign = true, CopyForward = true,
                            LabelEn = "Plan for next session",
                            LabelAr = "خطة الجلسة القادمة", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "hep_changes", Type = FieldTypes.Textarea,
                            LabelEn = "Home exercise changes",
                            LabelAr = "تعديلات التمارين المنزلية", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "next_visit", Type = FieldTypes.Date,
                            LabelEn = "Next visit",
                            LabelAr = "الزيارة القادمة", // TODO(ar-review)
                        },
                    ],
                },
            ],
        };
    }
}
