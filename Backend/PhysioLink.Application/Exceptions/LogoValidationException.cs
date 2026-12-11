namespace PhysioLink.Application.Exceptions
{
    /// <summary>
    /// Thrown when an uploaded clinic logo is empty, too large, or not a PNG, JPEG
    /// or WebP image. The API maps this to a 400 with the message.
    /// </summary>
    public class LogoValidationException : Exception
    {
        public LogoValidationException(string message) : base(message) { }
    }
}
