using static PhysioLink.Application.ClinicalNotes.Templates.TemplateParts;

namespace PhysioLink.Application.ClinicalNotes.Templates
{
    // Option lists new in the v4 templates. Once published, do not change a value here:
    // a later template version that needs a different list gets its own copy.
    // Arabic labels are drafts and must be reviewed by a physiotherapist partner
    // (search for TODO(ar-review)).
    public static class ClinicalOptionsV4
    {
        // What can be highlighted on the body illustration, head to foot. Right and left
        // are the patient's own. The AdminPanel draws a shape for every value
        // (Helpers/BodyMapArt.cs); ClinicalNoteV4FormTests checks that the two match.
        public static readonly IReadOnlyList<FieldOption> BodyMapRegions =
        [
            // Head & neck
            Opt("head", "Head", "الرأس"), // TODO(ar-review)
            .. Sides("sternocleidomastoid", "Sternocleidomastoid", "القصية الترقوية الخشائية"), // TODO(ar-review)
            .. Sides("upper_trapezius", "Upper trapezius", "شبه المنحرفة العلوية"), // TODO(ar-review)
            .. Sides("middle_lower_trapezius", "Middle / lower trapezius", "شبه المنحرفة الوسطى / السفلية"), // TODO(ar-review)
            // Shoulder & back
            .. Sides("anterior_deltoid", "Anterior deltoid", "الدالية الأمامية"), // TODO(ar-review)
            .. Sides("lateral_deltoid", "Lateral deltoid", "الدالية الجانبية"), // TODO(ar-review)
            .. Sides("posterior_deltoid", "Posterior deltoid", "الدالية الخلفية"), // TODO(ar-review)
            .. Sides("infraspinatus_teres", "Infraspinatus / teres", "تحت الشوكة / المدورة"), // TODO(ar-review)
            .. Sides("latissimus_dorsi", "Latissimus dorsi", "العريضة الظهرية"), // TODO(ar-review)
            .. Sides("erector_spinae", "Lumbar erector spinae", "الناصبة للفقار القطنية"), // TODO(ar-review)
            // Chest & abdomen
            .. Sides("pectoralis_upper", "Pectoralis major, upper", "الصدرية الكبرى، العلوية"), // TODO(ar-review)
            .. Sides("pectoralis_middle", "Pectoralis major, middle", "الصدرية الكبرى، الوسطى"), // TODO(ar-review)
            .. Sides("pectoralis_lower", "Pectoralis major, lower", "الصدرية الكبرى، السفلية"), // TODO(ar-review)
            .. Sides("serratus_anterior", "Serratus anterior", "المنشارية الأمامية"), // TODO(ar-review)
            .. Sides("rectus_abdominis_upper", "Rectus abdominis, upper", "المستقيمة البطنية، العلوية"), // TODO(ar-review)
            .. Sides("rectus_abdominis_lower", "Rectus abdominis, lower", "المستقيمة البطنية، السفلية"), // TODO(ar-review)
            .. Sides("external_oblique", "External oblique", "المائلة الخارجية"), // TODO(ar-review)
            // Arm
            .. Sides("biceps", "Biceps brachii", "ذات الرأسين العضدية"), // TODO(ar-review)
            .. Sides("triceps", "Triceps brachii", "ثلاثية الرؤوس العضدية"), // TODO(ar-review)
            .. Sides("elbow", "Elbow", "المرفق"), // TODO(ar-review)
            .. Sides("brachioradialis", "Brachioradialis", "العضدية الكعبرية"), // TODO(ar-review)
            .. Sides("wrist_flexors", "Wrist flexors", "قابضات الرسغ"), // TODO(ar-review)
            .. Sides("wrist_extensors", "Wrist extensors", "باسطات الرسغ"), // TODO(ar-review)
            .. Sides("wrist_hand", "Wrist / hand", "الرسغ / اليد"), // TODO(ar-review)
            // Hip & thigh
            .. Sides("gluteus_medius", "Gluteus medius", "الألوية الوسطى"), // TODO(ar-review)
            .. Sides("gluteus_maximus", "Gluteus maximus", "الألوية الكبرى"), // TODO(ar-review)
            .. Sides("tensor_fasciae_latae", "Tensor fasciae latae", "موترة اللفافة العريضة"), // TODO(ar-review)
            .. Sides("adductors", "Groin / adductors", "أصل الفخذ / المقربات"), // TODO(ar-review)
            .. Sides("rectus_femoris", "Rectus femoris", "المستقيمة الفخذية"), // TODO(ar-review)
            .. Sides("vastus_lateralis", "Vastus lateralis", "المتسعة الوحشية"), // TODO(ar-review)
            .. Sides("vastus_medialis", "Vastus medialis", "المتسعة الإنسية"), // TODO(ar-review)
            .. Sides("biceps_femoris", "Biceps femoris", "ذات الرأسين الفخذية"), // TODO(ar-review)
            .. Sides("medial_hamstrings", "Semitendinosus / semimembranosus", "نصف الوترية / نصف الغشائية"), // TODO(ar-review)
            // Knee, leg & foot
            .. Sides("knee", "Knee", "الركبة"), // TODO(ar-review)
            .. Sides("tibialis_anterior", "Tibialis anterior", "الظنبوبية الأمامية"), // TODO(ar-review)
            .. Sides("peroneals", "Peroneals", "الشظويات"), // TODO(ar-review)
            .. Sides("gastrocnemius_medial", "Gastrocnemius, medial", "التوأمية الإنسية"), // TODO(ar-review)
            .. Sides("gastrocnemius_lateral", "Gastrocnemius, lateral", "التوأمية الوحشية"), // TODO(ar-review)
            .. Sides("achilles_tendon", "Achilles tendon", "وتر العرقوب"), // TODO(ar-review)
            .. Sides("ankle_foot", "Ankle / foot", "الكاحل / القدم"), // TODO(ar-review)
        ];

        private static FieldOption[] Sides(string value, string labelEn, string labelAr) =>
        [
            Opt($"{value}_right", $"{labelEn} (right)", $"{labelAr} (يمين)"), // TODO(ar-review)
            Opt($"{value}_left", $"{labelEn} (left)", $"{labelAr} (يسار)"), // TODO(ar-review)
        ];
    }
}
