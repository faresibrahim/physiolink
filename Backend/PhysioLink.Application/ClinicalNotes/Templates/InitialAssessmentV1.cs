using PhysioLink.Domain.Enums;
using static PhysioLink.Application.ClinicalNotes.Templates.TemplateParts;

namespace PhysioLink.Application.ClinicalNotes.Templates
{
    // initial_assessment v1. Once a note has been saved against this version, do not
    // edit it in place: copy this file to InitialAssessmentV2 and change the copy.
    // Arabic labels are drafts and must be reviewed by a physiotherapist partner
    // before the pilot (search for TODO(ar-review)).
    public static class InitialAssessmentV1
    {
        public const string Key = "initial_assessment";
        public const int Version = 1;

        public static readonly TemplateDefinition Definition = new()
        {
            Key = Key,
            Version = Version,
            NoteType = ClinicalNoteType.InitialAssessment,
            TitleEn = "Initial assessment",
            TitleAr = "التقييم الأولي", // TODO(ar-review)
            Sections =
            [
                new()
                {
                    Key = "header",
                    TitleEn = "Referral & diagnosis",
                    TitleAr = "الإحالة والتشخيص", // TODO(ar-review)
                    Fields =
                    [
                        new()
                        {
                            Key = "referral_source", Type = FieldTypes.Select,
                            LabelEn = "Referral source",
                            LabelAr = "مصدر الإحالة", // TODO(ar-review)
                            Options =
                            [
                                Opt("self", "Self-referred", "إحالة ذاتية"), // TODO(ar-review)
                                Opt("physician", "Physician", "طبيب"), // TODO(ar-review)
                                Opt("other", "Other", "أخرى"), // TODO(ar-review)
                            ],
                        },
                        new()
                        {
                            Key = "referring_physician", Type = FieldTypes.Text,
                            LabelEn = "Referring physician",
                            LabelAr = "الطبيب المُحيل", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "medical_diagnosis", Type = FieldTypes.Text,
                            LabelEn = "Medical diagnosis",
                            LabelAr = "التشخيص الطبي", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "body_region", Type = FieldTypes.MultiSelect,
                            LabelEn = "Body region",
                            LabelAr = "المنطقة المصابة", // TODO(ar-review)
                            Options =
                            [
                                Opt("neck", "Neck", "الرقبة"), // TODO(ar-review)
                                Opt("shoulder", "Shoulder", "الكتف"), // TODO(ar-review)
                                Opt("elbow", "Elbow", "المرفق"), // TODO(ar-review)
                                Opt("wrist_hand", "Wrist / hand", "الرسغ / اليد"), // TODO(ar-review)
                                Opt("thoracic", "Thoracic spine", "العمود الفقري الصدري"), // TODO(ar-review)
                                Opt("lumbar", "Lumbar spine", "العمود الفقري القطني"), // TODO(ar-review)
                                Opt("hip", "Hip", "الورك"), // TODO(ar-review)
                                Opt("knee", "Knee", "الركبة"), // TODO(ar-review)
                                Opt("ankle_foot", "Ankle / foot", "الكاحل / القدم"), // TODO(ar-review)
                                Opt("other", "Other", "أخرى"), // TODO(ar-review)
                            ],
                        },
                        new()
                        {
                            Key = "side", Type = FieldTypes.Select,
                            LabelEn = "Side",
                            LabelAr = "الجهة", // TODO(ar-review)
                            Options =
                            [
                                Opt("left", "Left", "أيسر"), // TODO(ar-review)
                                Opt("right", "Right", "أيمن"), // TODO(ar-review)
                                Opt("bilateral", "Bilateral", "ثنائي الجانب"), // TODO(ar-review)
                                Opt("na", "N/A", "لا ينطبق"), // TODO(ar-review)
                            ],
                        },
                    ],
                },
                new()
                {
                    Key = "subjective",
                    TitleEn = "Subjective",
                    TitleAr = "المعلومات الذاتية", // TODO(ar-review)
                    Fields =
                    [
                        new()
                        {
                            Key = "chief_complaint", Type = FieldTypes.Textarea, RequiredToSign = true,
                            LabelEn = "Chief complaint",
                            LabelAr = "الشكوى الرئيسية", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "history_present_condition", Type = FieldTypes.Textarea,
                            LabelEn = "History of present condition",
                            LabelAr = "تاريخ الحالة الحالية", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "onset_date", Type = FieldTypes.Date,
                            LabelEn = "Onset date",
                            LabelAr = "تاريخ بدء الأعراض", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "mechanism_of_injury", Type = FieldTypes.Text,
                            LabelEn = "Mechanism of injury",
                            LabelAr = "آلية الإصابة", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "pain_current", Type = FieldTypes.Scale, PromoteTo = PromoteTargets.PainScore,
                            Min = FieldLimits.ScaleMin, Max = FieldLimits.ScaleMax,
                            LabelEn = "Current pain (NPRS)",
                            LabelAr = "شدة الألم الحالية (NPRS)", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "pain_worst", Type = FieldTypes.Scale,
                            Min = FieldLimits.ScaleMin, Max = FieldLimits.ScaleMax,
                            LabelEn = "Worst pain",
                            LabelAr = "أشد ألم", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "pain_best", Type = FieldTypes.Scale,
                            Min = FieldLimits.ScaleMin, Max = FieldLimits.ScaleMax,
                            LabelEn = "Best pain",
                            LabelAr = "أخف ألم", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "pain_quality", Type = FieldTypes.MultiSelect,
                            LabelEn = "Pain quality",
                            LabelAr = "طبيعة الألم", // TODO(ar-review)
                            Options =
                            [
                                Opt("sharp", "Sharp", "حاد"), // TODO(ar-review)
                                Opt("dull", "Dull", "مبهم"), // TODO(ar-review)
                                Opt("aching", "Aching", "وجع مستمر"), // TODO(ar-review)
                                Opt("burning", "Burning", "حارق"), // TODO(ar-review)
                                Opt("tingling", "Tingling", "وخز"), // TODO(ar-review)
                                Opt("numbness", "Numbness", "خدر"), // TODO(ar-review)
                                Opt("throbbing", "Throbbing", "نابض"), // TODO(ar-review)
                            ],
                        },
                        new()
                        {
                            Key = "aggravating_factors", Type = FieldTypes.Textarea,
                            LabelEn = "Aggravating factors",
                            LabelAr = "العوامل المُفاقِمة", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "easing_factors", Type = FieldTypes.Textarea,
                            LabelEn = "Easing factors",
                            LabelAr = "العوامل المُخفِّفة", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "pattern_24h", Type = FieldTypes.Textarea,
                            LabelEn = "24-hour pattern",
                            LabelAr = "نمط الأعراض خلال 24 ساعة", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "past_medical_history", Type = FieldTypes.Textarea,
                            LabelEn = "Past medical history",
                            LabelAr = "التاريخ المرضي السابق", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "medications", Type = FieldTypes.Textarea,
                            LabelEn = "Medications",
                            LabelAr = "الأدوية", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "red_flags", Type = FieldTypes.Checklist,
                            LabelEn = "Red-flag screen",
                            LabelAr = "فحص العلامات التحذيرية", // TODO(ar-review)
                            Options =
                            [
                                Opt("none", "None identified", "لا توجد"), // TODO(ar-review)
                                Opt("weight_loss", "Unexplained weight loss", "فقدان وزن غير مبرَّر"), // TODO(ar-review)
                                Opt("night_pain", "Night pain unrelieved by rest", "ألم ليلي لا يخف بالراحة"), // TODO(ar-review)
                                Opt("bowel_bladder", "Bowel / bladder changes", "تغيّرات في وظيفة الأمعاء / المثانة"), // TODO(ar-review)
                                Opt("saddle_anaesthesia", "Saddle anaesthesia", "خدر في منطقة السرج"), // TODO(ar-review)
                                Opt("fever_malaise", "Fever / malaise", "حمّى / توعّك"), // TODO(ar-review)
                                Opt("cancer_history", "History of cancer", "تاريخ إصابة بالسرطان"), // TODO(ar-review)
                                Opt("recent_trauma", "Recent trauma", "إصابة حديثة"), // TODO(ar-review)
                            ],
                        },
                        new()
                        {
                            Key = "occupation_activity", Type = FieldTypes.Text,
                            LabelEn = "Occupation / activity level",
                            LabelAr = "المهنة / مستوى النشاط", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "patient_goals", Type = FieldTypes.Textarea,
                            LabelEn = "Patient goals",
                            LabelAr = "أهداف المريض", // TODO(ar-review)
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
                            Key = "observation_posture", Type = FieldTypes.Textarea,
                            LabelEn = "Observation / posture",
                            LabelAr = "الملاحظة / القوام", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "palpation", Type = FieldTypes.Textarea,
                            LabelEn = "Palpation",
                            LabelAr = "الجسّ", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "rom", Type = FieldTypes.Table, Columns = ClinicalOptionsV1.RomColumns,
                            LabelEn = "Range of motion",
                            LabelAr = "المدى الحركي", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "strength_mmt", Type = FieldTypes.Table,
                            LabelEn = "Strength (MMT)",
                            LabelAr = "القوة العضلية (MMT)", // TODO(ar-review)
                            Columns =
                            [
                                new()
                                {
                                    Key = "muscle", Type = TableColumnTypes.Text,
                                    LabelEn = "Muscle / group",
                                    LabelAr = "العضلة / المجموعة العضلية", // TODO(ar-review)
                                },
                                new()
                                {
                                    Key = "side", Type = TableColumnTypes.Select, Options = ClinicalOptionsV1.LeftRight,
                                    LabelEn = "Side",
                                    LabelAr = "الجهة", // TODO(ar-review)
                                },
                                new()
                                {
                                    Key = "grade", Type = TableColumnTypes.Select,
                                    LabelEn = "Grade",
                                    LabelAr = "الدرجة", // TODO(ar-review)
                                    Options =
                                    [
                                        Opt("0", "0", "0"),
                                        Opt("1", "1", "1"),
                                        Opt("2", "2", "2"),
                                        Opt("3", "3", "3"),
                                        Opt("3+", "3+", "3+"),
                                        Opt("4-", "4-", "4-"),
                                        Opt("4", "4", "4"),
                                        Opt("4+", "4+", "4+"),
                                        Opt("5", "5", "5"),
                                    ],
                                },
                                new()
                                {
                                    Key = "notes", Type = TableColumnTypes.Text,
                                    LabelEn = "Notes",
                                    LabelAr = "ملاحظات", // TODO(ar-review)
                                },
                            ],
                        },
                        new()
                        {
                            Key = "special_tests", Type = FieldTypes.Table,
                            LabelEn = "Special tests",
                            LabelAr = "الاختبارات الخاصة", // TODO(ar-review)
                            Columns =
                            [
                                new()
                                {
                                    Key = "test", Type = TableColumnTypes.Text,
                                    LabelEn = "Test",
                                    LabelAr = "الاختبار", // TODO(ar-review)
                                },
                                new()
                                {
                                    Key = "side", Type = TableColumnTypes.Select, Options = ClinicalOptionsV1.LeftRight,
                                    LabelEn = "Side",
                                    LabelAr = "الجهة", // TODO(ar-review)
                                },
                                new()
                                {
                                    Key = "result", Type = TableColumnTypes.Select,
                                    LabelEn = "Result",
                                    LabelAr = "النتيجة", // TODO(ar-review)
                                    Options =
                                    [
                                        Opt("positive", "Positive", "إيجابي"), // TODO(ar-review)
                                        Opt("negative", "Negative", "سلبي"), // TODO(ar-review)
                                        Opt("equivocal", "Equivocal", "غير حاسم"), // TODO(ar-review)
                                    ],
                                },
                                new()
                                {
                                    Key = "notes", Type = TableColumnTypes.Text,
                                    LabelEn = "Notes",
                                    LabelAr = "ملاحظات", // TODO(ar-review)
                                },
                            ],
                        },
                        new()
                        {
                            Key = "neuro_screen", Type = FieldTypes.Textarea,
                            LabelEn = "Neurological screen",
                            LabelAr = "الفحص العصبي", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "outcome_measures", Type = FieldTypes.Table,
                            LabelEn = "Outcome measures",
                            LabelAr = "مقاييس النتائج", // TODO(ar-review)
                            HelpEn = "e.g. ODI, NDI, LEFS, DASH",
                            HelpAr = "مثل ODI، NDI، LEFS، DASH", // TODO(ar-review)
                            Columns =
                            [
                                new()
                                {
                                    Key = "measure", Type = TableColumnTypes.Text,
                                    LabelEn = "Measure",
                                    LabelAr = "المقياس", // TODO(ar-review)
                                },
                                new()
                                {
                                    Key = "score", Type = TableColumnTypes.Number,
                                    LabelEn = "Score",
                                    LabelAr = "الدرجة", // TODO(ar-review)
                                },
                                new()
                                {
                                    Key = "notes", Type = TableColumnTypes.Text,
                                    LabelEn = "Notes",
                                    LabelAr = "ملاحظات", // TODO(ar-review)
                                },
                            ],
                        },
                        new()
                        {
                            Key = "gait_balance_function", Type = FieldTypes.Textarea,
                            LabelEn = "Gait / balance / function",
                            LabelAr = "المشي / التوازن / الأداء الوظيفي", // TODO(ar-review)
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
                            Key = "clinical_impression", Type = FieldTypes.Textarea, RequiredToSign = true,
                            LabelEn = "Clinical impression / PT diagnosis",
                            LabelAr = "الانطباع السريري / التشخيص الفيزيائي", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "problem_list", Type = FieldTypes.Textarea,
                            LabelEn = "Problem list",
                            LabelAr = "قائمة المشكلات", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "prognosis", Type = FieldTypes.Select,
                            LabelEn = "Prognosis",
                            LabelAr = "المآل المتوقع", // TODO(ar-review)
                            Options =
                            [
                                Opt("good", "Good", "جيد"), // TODO(ar-review)
                                Opt("fair", "Fair", "متوسط"), // TODO(ar-review)
                                Opt("poor", "Poor", "ضعيف"), // TODO(ar-review)
                            ],
                        },
                        new()
                        {
                            Key = "short_term_goals", Type = FieldTypes.Table,
                            LabelEn = "Short-term goals",
                            LabelAr = "الأهداف قصيرة المدى", // TODO(ar-review)
                            Columns = GoalColumns,
                        },
                        new()
                        {
                            Key = "long_term_goals", Type = FieldTypes.Table,
                            LabelEn = "Long-term goals",
                            LabelAr = "الأهداف طويلة المدى", // TODO(ar-review)
                            Columns = GoalColumns,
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
                            Key = "frequency_per_week", Type = FieldTypes.Number, Min = 1, Max = 14,
                            UnitEn = "sessions / week",
                            UnitAr = "جلسات / أسبوع", // TODO(ar-review)
                            LabelEn = "Frequency",
                            LabelAr = "عدد الجلسات", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "duration_weeks", Type = FieldTypes.Number, Min = 1, Max = 52,
                            UnitEn = "weeks",
                            UnitAr = "أسابيع", // TODO(ar-review)
                            LabelEn = "Duration",
                            LabelAr = "المدة", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "interventions", Type = FieldTypes.MultiSelect, Options = ClinicalOptionsV1.Interventions,
                            LabelEn = "Planned interventions",
                            LabelAr = "التدخلات العلاجية المخطط لها", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "plan_details", Type = FieldTypes.Textarea, RequiredToSign = true,
                            LabelEn = "Plan details",
                            LabelAr = "تفاصيل الخطة", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "hep_notes", Type = FieldTypes.Textarea,
                            LabelEn = "Home exercise program notes",
                            LabelAr = "ملاحظات برنامج التمارين المنزلية", // TODO(ar-review)
                        },
                        new()
                        {
                            Key = "next_review_date", Type = FieldTypes.Date,
                            LabelEn = "Next review date",
                            LabelAr = "موعد إعادة التقييم القادم", // TODO(ar-review)
                        },
                    ],
                },
            ],
        };

        private static IReadOnlyList<TableColumn> GoalColumns =>
        [
            new()
            {
                Key = "goal", Type = TableColumnTypes.Text,
                LabelEn = "Goal",
                LabelAr = "الهدف", // TODO(ar-review)
            },
            new()
            {
                Key = "target_date", Type = TableColumnTypes.Date,
                LabelEn = "Target date",
                LabelAr = "التاريخ المستهدف", // TODO(ar-review)
            },
        ];
    }
}
