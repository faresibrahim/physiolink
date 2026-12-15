namespace PhysioLink.Application.Exceptions
{
    /// <summary>
    /// Thrown when an uploaded profile photo is empty, too large, or not a PNG, JPEG
    /// or WebP image. The API maps this to a 400 with the message.
    /// </summary>
    public class ProfilePhotoValidationException : Exception
    {
        public ProfilePhotoValidationException(string message) : base(message) { }
    }
}
