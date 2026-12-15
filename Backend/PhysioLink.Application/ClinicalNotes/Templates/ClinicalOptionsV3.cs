using static PhysioLink.Application.ClinicalNotes.Templates.TemplateParts;

namespace PhysioLink.Application.ClinicalNotes.Templates
{
    // Option lists new in the v3 templates. Once published, do not change a value here:
    // a later template version that needs a different list gets its own copy.
    // Arabic labels are drafts and must be reviewed by a physiotherapist partner
    // (search for TODO(ar-review)). The special-test lists are a starting point:
    // the pilot physiotherapists will add and remove tests.
    public static class ClinicalOptionsV3
    {
        // v2's list (self / physician / other) plus the usual referrers.
        public static readonly IReadOnlyList<FieldOption> ReferralSources =
        [
            Opt("self", "Self-referred", "إحالة ذاتية"), // TODO(ar-review)
            Opt("family_friend", "Family / friend", "أحد الأقارب / صديق"), // TODO(ar-review)
            Opt("gp", "General practitioner", "طبيب عام"), // TODO(ar-review)
            Opt("orthopedic", "Orthopedic surgeon", "جرّاح عظام"), // TODO(ar-review)
            Opt("neurologist", "Neurologist / neurosurgeon", "طبيب أعصاب / جرّاح أعصاب"), // TODO(ar-review)
            Opt("rheumatologist", "Rheumatologist", "طبيب روماتيزم"), // TODO(ar-review)
            Opt("sports_medicine", "Sports medicine physician", "طبيب طب رياضي"), // TODO(ar-review)
            Opt("rehab_physician", "Rehabilitation physician", "طبيب تأهيل"), // TODO(ar-review)
            Opt("hospital", "Hospital / emergency department", "مستشفى / قسم الطوارئ"), // TODO(ar-review)
            Opt("physiotherapist", "Another physiotherapist", "أخصائي علاج طبيعي آخر"), // TODO(ar-review)
            Opt("insurance_employer", "Insurance / employer", "التأمين / جهة العمل"), // TODO(ar-review)
            Opt("physician", "Other physician", "طبيب آخر"), // TODO(ar-review)
            Opt("other", "Other", "أخرى"), // TODO(ar-review)
        ];

        // The special tests offered for each choice of the body-region field. A test is
        // stored as "{region}_{test}" so values are unique across the whole list, and its
        // Group is the region. "Other" has no list: use the notes field.
        public static readonly IReadOnlyList<FieldOption> SpecialTests =
        [
            // neck
            Opt("neck", "neck_spurling", "Spurling's test", "اختبار سبيرلنغ"), // TODO(ar-review)
            Opt("neck", "neck_distraction", "Cervical distraction test", "اختبار الشد العنقي"), // TODO(ar-review)
            Opt("neck", "neck_ultt1", "Upper limb tension test (median nerve)", "اختبار شد الطرف العلوي (العصب المتوسط)"), // TODO(ar-review)
            Opt("neck", "neck_flexion_rotation", "Cervical flexion-rotation test", "اختبار الثني والدوران العنقي"), // TODO(ar-review)
            Opt("neck", "neck_deep_neck_flexors", "Deep neck flexor endurance test", "اختبار تحمّل العضلات القابضة العميقة للرقبة"), // TODO(ar-review)
            Opt("neck", "neck_bakody", "Shoulder abduction (Bakody) sign", "علامة تبعيد الكتف (باكودي)"), // TODO(ar-review)
            Opt("neck", "neck_sharp_purser", "Sharp-Purser test", "اختبار شارب-بورسر"), // TODO(ar-review)
            // shoulder
            Opt("shoulder", "shoulder_neer", "Neer test", "اختبار نير"), // TODO(ar-review)
            Opt("shoulder", "shoulder_hawkins_kennedy", "Hawkins-Kennedy test", "اختبار هوكنز-كينيدي"), // TODO(ar-review)
            Opt("shoulder", "shoulder_empty_can", "Empty can (Jobe) test", "اختبار العلبة الفارغة (جوب)"), // TODO(ar-review)
            Opt("shoulder", "shoulder_painful_arc", "Painful arc", "القوس المؤلم"), // TODO(ar-review)
            Opt("shoulder", "shoulder_drop_arm", "Drop arm test", "اختبار سقوط الذراع"), // TODO(ar-review)
            Opt("shoulder", "shoulder_er_lag", "External rotation lag sign", "علامة تأخّر الدوران الخارجي"), // TODO(ar-review)
            Opt("shoulder", "shoulder_speed", "Speed's test", "اختبار سبيد"), // TODO(ar-review)
            Opt("shoulder", "shoulder_yergason", "Yergason's test", "اختبار يرغاسون"), // TODO(ar-review)
            Opt("shoulder", "shoulder_obrien", "O'Brien's (active compression) test", "اختبار أوبراين (الضغط الفعّال)"), // TODO(ar-review)
            Opt("shoulder", "shoulder_apprehension", "Apprehension test", "اختبار التخوّف"), // TODO(ar-review)
            Opt("shoulder", "shoulder_relocation", "Relocation test", "اختبار إعادة التموضع"), // TODO(ar-review)
            Opt("shoulder", "shoulder_sulcus", "Sulcus sign", "علامة الأخدود"), // TODO(ar-review)
            Opt("shoulder", "shoulder_cross_body", "Cross-body adduction test", "اختبار التقريب عبر الجسم"), // TODO(ar-review)
            Opt("shoulder", "shoulder_belly_press", "Belly-press / lift-off test", "اختبار ضغط البطن / الرفع عن الظهر"), // TODO(ar-review)
            // elbow
            Opt("elbow", "elbow_cozen", "Cozen's test (lateral epicondylitis)", "اختبار كوزن (التهاب اللقيمة الوحشية)"), // TODO(ar-review)
            Opt("elbow", "elbow_mill", "Mill's test", "اختبار ميل"), // TODO(ar-review)
            Opt("elbow", "elbow_golfers_elbow", "Golfer's elbow test (medial epicondylitis)", "اختبار مرفق لاعب الغولف (التهاب اللقيمة الإنسية)"), // TODO(ar-review)
            Opt("elbow", "elbow_varus_stress", "Varus stress test", "اختبار الإجهاد نحو الداخل (Varus)"), // TODO(ar-review)
            Opt("elbow", "elbow_valgus_stress", "Valgus stress test", "اختبار الإجهاد نحو الخارج (Valgus)"), // TODO(ar-review)
            Opt("elbow", "elbow_tinel_cubital", "Tinel's sign (cubital tunnel)", "علامة تينيل (النفق المرفقي)"), // TODO(ar-review)
            Opt("elbow", "elbow_elbow_flexion", "Elbow flexion test", "اختبار ثني المرفق"), // TODO(ar-review)
            // wrist_hand
            Opt("wrist_hand", "wrist_hand_phalen", "Phalen's test", "اختبار فالن"), // TODO(ar-review)
            Opt("wrist_hand", "wrist_hand_tinel_carpal", "Tinel's sign (carpal tunnel)", "علامة تينيل (النفق الرسغي)"), // TODO(ar-review)
            Opt("wrist_hand", "wrist_hand_carpal_compression", "Carpal compression (Durkan) test", "اختبار ضغط النفق الرسغي (دوركان)"), // TODO(ar-review)
            Opt("wrist_hand", "wrist_hand_finkelstein", "Finkelstein's test", "اختبار فينكلشتاين"), // TODO(ar-review)
            Opt("wrist_hand", "wrist_hand_watson", "Watson's (scaphoid shift) test", "اختبار واتسون (إزاحة الزورقي)"), // TODO(ar-review)
            Opt("wrist_hand", "wrist_hand_tfcc_load", "TFCC load test", "اختبار تحميل الغضروف الليفي المثلثي"), // TODO(ar-review)
            Opt("wrist_hand", "wrist_hand_cmc_grind", "Thumb CMC grind test", "اختبار طحن مفصل قاعدة الإبهام"), // TODO(ar-review)
            Opt("wrist_hand", "wrist_hand_froment", "Froment's sign", "علامة فرومنت"), // TODO(ar-review)
            // thoracic
            Opt("thoracic", "thoracic_adams", "Adam's forward bend test", "اختبار آدمز للانحناء الأمامي"), // TODO(ar-review)
            Opt("thoracic", "thoracic_chest_expansion", "Chest expansion", "اتساع الصدر"), // TODO(ar-review)
            Opt("thoracic", "thoracic_rib_spring", "Rib spring test", "اختبار ضغط الأضلاع"), // TODO(ar-review)
            Opt("thoracic", "thoracic_slump", "Slump test", "اختبار الانهيار (Slump)"), // TODO(ar-review)
            // lumbar
            Opt("lumbar", "lumbar_slr", "Straight leg raise (SLR)", "رفع الساق المستقيمة (SLR)"), // TODO(ar-review)
            Opt("lumbar", "lumbar_crossed_slr", "Crossed straight leg raise", "رفع الساق المستقيمة المتصالب"), // TODO(ar-review)
            Opt("lumbar", "lumbar_slump", "Slump test", "اختبار الانهيار (Slump)"), // TODO(ar-review)
            Opt("lumbar", "lumbar_femoral_nerve", "Femoral nerve stretch (prone knee bend)", "شد العصب الفخذي (ثني الركبة وضعية الانبطاح)"), // TODO(ar-review)
            Opt("lumbar", "lumbar_prone_instability", "Prone instability test", "اختبار عدم الثبات في وضعية الانبطاح"), // TODO(ar-review)
            Opt("lumbar", "lumbar_kemp", "Kemp's (quadrant) test", "اختبار كيمب"), // TODO(ar-review)
            Opt("lumbar", "lumbar_sij_thigh_thrust", "SI joint: thigh thrust", "المفصل العجزي الحرقفي: دفع الفخذ"), // TODO(ar-review)
            Opt("lumbar", "lumbar_sij_distraction", "SI joint: distraction", "المفصل العجزي الحرقفي: التباعد"), // TODO(ar-review)
            Opt("lumbar", "lumbar_sij_compression", "SI joint: compression", "المفصل العجزي الحرقفي: الضغط"), // TODO(ar-review)
            Opt("lumbar", "lumbar_sij_sacral_thrust", "SI joint: sacral thrust", "المفصل العجزي الحرقفي: دفع العجز"), // TODO(ar-review)
            Opt("lumbar", "lumbar_gaenslen", "Gaenslen's test", "اختبار غينسلن"), // TODO(ar-review)
            // hip
            Opt("hip", "hip_faber", "FABER (Patrick's) test", "اختبار FABER (باتريك)"), // TODO(ar-review)
            Opt("hip", "hip_fadir", "FADIR test", "اختبار FADIR"), // TODO(ar-review)
            Opt("hip", "hip_thomas", "Thomas test", "اختبار توماس"), // TODO(ar-review)
            Opt("hip", "hip_trendelenburg", "Trendelenburg test", "اختبار ترندلنبرغ"), // TODO(ar-review)
            Opt("hip", "hip_ober", "Ober's test", "اختبار أوبر"), // TODO(ar-review)
            Opt("hip", "hip_hip_scour", "Hip scour (quadrant) test", "اختبار الاحتكاك (Scour) للورك"), // TODO(ar-review)
            Opt("hip", "hip_log_roll", "Log roll test", "اختبار تدحرج الساق"), // TODO(ar-review)
            Opt("hip", "hip_ely", "Ely's test", "اختبار إيلي"), // TODO(ar-review)
            // knee
            Opt("knee", "knee_lachman", "Lachman test", "اختبار لاكمان"), // TODO(ar-review)
            Opt("knee", "knee_anterior_drawer", "Anterior drawer test", "اختبار السحب الأمامي"), // TODO(ar-review)
            Opt("knee", "knee_posterior_drawer", "Posterior drawer test", "اختبار السحب الخلفي"), // TODO(ar-review)
            Opt("knee", "knee_posterior_sag", "Posterior sag sign", "علامة الهبوط الخلفي"), // TODO(ar-review)
            Opt("knee", "knee_valgus_stress", "Valgus stress test", "اختبار الإجهاد نحو الخارج (Valgus)"), // TODO(ar-review)
            Opt("knee", "knee_varus_stress", "Varus stress test", "اختبار الإجهاد نحو الداخل (Varus)"), // TODO(ar-review)
            Opt("knee", "knee_mcmurray", "McMurray's test", "اختبار ماكموري"), // TODO(ar-review)
            Opt("knee", "knee_thessaly", "Thessaly test", "اختبار ثيساليا"), // TODO(ar-review)
            Opt("knee", "knee_apley", "Apley's grind test", "اختبار أبلي"), // TODO(ar-review)
            Opt("knee", "knee_patellar_grind", "Patellar grind (Clarke's) test", "اختبار طحن الرضفة (كلارك)"), // TODO(ar-review)
            Opt("knee", "knee_patellar_apprehension", "Patellar apprehension test", "اختبار تخوّف الرضفة"), // TODO(ar-review)
            Opt("knee", "knee_effusion", "Effusion (patellar tap / sweep) test", "اختبار الانصباب (نقر الرضفة / المسح)"), // TODO(ar-review)
            // ankle_foot
            Opt("ankle_foot", "ankle_foot_anterior_drawer", "Anterior drawer test (ankle)", "اختبار السحب الأمامي (الكاحل)"), // TODO(ar-review)
            Opt("ankle_foot", "ankle_foot_talar_tilt", "Talar tilt test", "اختبار ميلان الكاحل (Talar tilt)"), // TODO(ar-review)
            Opt("ankle_foot", "ankle_foot_squeeze", "Squeeze test (syndesmosis)", "اختبار الضغط (الارتفاق الظنبوبي الشظوي)"), // TODO(ar-review)
            Opt("ankle_foot", "ankle_foot_external_rotation", "External rotation (Kleiger) test", "اختبار الدوران الخارجي (كلايغر)"), // TODO(ar-review)
            Opt("ankle_foot", "ankle_foot_thompson", "Thompson test (Achilles)", "اختبار تومسون (وتر العرقوب)"), // TODO(ar-review)
            Opt("ankle_foot", "ankle_foot_windlass", "Windlass test", "اختبار الونش (Windlass)"), // TODO(ar-review)
            Opt("ankle_foot", "ankle_foot_navicular_drop", "Navicular drop test", "اختبار هبوط العظم الزورقي"), // TODO(ar-review)
            Opt("ankle_foot", "ankle_foot_morton", "Morton's (metatarsal squeeze) test", "اختبار مورتون (ضغط مشط القدم)"), // TODO(ar-review)
        ];
    }
}
