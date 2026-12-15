namespace PhysioLink.Domain.Entities
{
    // A profile's own picture, set on the admin panel's Settings page and shown on the
    // profile picker. Its own table, not columns on ClinicProfile, so listing profiles never
    // pulls image bytes. At most one live (not deleted) photo per profile. Bytes live in
    // the row (bytea) because Railway's container disk is ephemeral. UpdatedAt is the
    // version the panel puts in the picture's URL.
    public class ProfilePhoto : ClinicScopedEntity
    {
        public Guid ProfilePhotoId { get; set; }

        public Guid ClinicProfileId { get; set; }

        // image/png, image/jpeg or image/webp (checked against the file's bytes).
        public string ContentType { get; set; } = string.Empty;

        public long SizeBytes { get; set; }

        public byte[] Content { get; set; } = [];

        public ProfilePhoto() { }

        public ProfilePhoto(Guid clinicId, Guid clinicProfileId, string contentType, byte[] content)
        {
            ProfilePhotoId = Guid.NewGuid();
            ClinicId = clinicId;
            ClinicProfileId = clinicProfileId;
            ContentType = contentType;
            SizeBytes = content.Length;
            Content = content;
        }
    }
}
