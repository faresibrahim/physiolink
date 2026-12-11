namespace PhysioLink.Domain.Entities
{
    // The clinic's logo, set on the admin panel's Settings page and printed on the
    // letterhead of clinical notes. Its own table, not columns on Clinic, so the
    // queries that load or include a Clinic never pull image bytes. At most one live
    // (not deleted) logo per clinic: a filtered unique index on ClinicId.
    // Bytes live in the row (bytea) because Railway's container disk is ephemeral.
    public class ClinicLogo : ClinicScopedEntity
    {
        public Guid ClinicLogoId { get; set; }

        // image/png, image/jpeg or image/webp (checked against the file's bytes).
        public string ContentType { get; set; } = string.Empty;

        public long SizeBytes { get; set; }

        public byte[] Content { get; set; } = [];

        public ClinicLogo() { }

        public ClinicLogo(Guid clinicId, string contentType, byte[] content)
        {
            ClinicLogoId = Guid.NewGuid();
            ClinicId = clinicId;
            ContentType = contentType;
            SizeBytes = content.Length;
            Content = content;
        }
    }
}
