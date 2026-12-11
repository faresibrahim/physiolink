using PhysioLink.Application.ClinicalNotes.Templates;
using PhysioLink.Domain.Enums;

namespace PhysioLink.Application.Interfaces
{
    // The code-defined clinical note templates. Singleton; the set is fixed at startup.
    public interface IClinicalNoteTemplateRegistry
    {
        // The highest version of a template key, or null if the key is unknown.
        TemplateDefinition? GetLatest(string key);

        // One exact version (used to render and validate an existing note), or null.
        TemplateDefinition? Get(string key, int version);

        // The template a new note of this type starts with, or null if none exists.
        TemplateDefinition? GetLatestForNoteType(ClinicalNoteType noteType);

        // The latest version of every template key.
        IReadOnlyList<TemplateDefinition> GetAllLatest();
    }
}
