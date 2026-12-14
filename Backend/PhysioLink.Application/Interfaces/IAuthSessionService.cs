using PhysioLink.Domain.Entities;

namespace PhysioLink.Application.Interfaces
{
    // The admin panel's refresh tokens: one AuthSession per sign-in, so signing in on
    // one device doesn't sign another out. Tokens are stored hashed; never log one.
    public interface IAuthSessionService
    {
        // Both return the refresh token.
        Task<string> StartClinicSessionAsync(Guid userId, CancellationToken ct = default);
        Task<string> StartProfileSessionAsync(Guid userId, ClinicProfile profile, bool keepSignedIn, CancellationToken ct = default);

        // Null when the token is unknown, expired, replaced, or of the other kind.
        Task<AuthSession?> FindClinicSessionAsync(string token, CancellationToken ct = default);
        Task<AuthSession?> FindProfileSessionAsync(string token, CancellationToken ct = default);

        // The refresh token to use from now on, given the one that found the session.
        // Two tabs refreshing together get the same one. Null when the session ended
        // in the meantime.
        Task<string?> RotateAsync(AuthSession session, string token, CancellationToken ct = default);

        Task EndAsync(AuthSession session, CancellationToken ct = default);

        // Signs every device out of this clinic login, open profiles included, except the
        // session named.
        Task EndAllAsync(Guid userId, Guid? exceptSessionId = null, CancellationToken ct = default);
    }
}
