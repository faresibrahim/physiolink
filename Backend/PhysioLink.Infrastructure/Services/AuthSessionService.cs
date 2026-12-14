using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Infrastructure.Services
{
    public class AuthSessionService : IAuthSessionService
    {
        // How long a replaced token still works, for a second tab that sent it at the
        // same moment, or a page that was closed before it stored the new one.
        public static readonly TimeSpan RotationOverlap = TimeSpan.FromSeconds(60);

        private readonly PhysioLinkDbContext _db;
        private readonly ITokenService _tokens;

        public AuthSessionService(PhysioLinkDbContext db, ITokenService tokens)
        {
            _db = db;
            _tokens = tokens;
        }

        public Task<string> StartClinicSessionAsync(Guid userId, CancellationToken ct = default) =>
            StartAsync(userId, (hash, now) => AuthSession.ForClinic(userId, hash, now), ct);

        public Task<string> StartProfileSessionAsync(Guid userId, ClinicProfile profile, bool keepSignedIn, CancellationToken ct = default) =>
            StartAsync(userId, (hash, now) => AuthSession.ForProfile(userId, profile, keepSignedIn, hash, now), ct);

        private async Task<string> StartAsync(Guid userId, Func<string, DateTime, AuthSession> create, CancellationToken ct)
        {
            var now = DateTime.UtcNow;

            // Nothing else cleans up devices that were never signed out.
            await _db.AuthSessions
                .Where(s => s.ApplicationUserId == userId && s.ExpiresAtUtc <= now)
                .ExecuteDeleteAsync(ct);

            var token = _tokens.GenerateRefreshToken();
            _db.AuthSessions.Add(create(HashOf(token), now));
            await _db.SaveChangesAsync(ct);
            return token;
        }

        public Task<AuthSession?> FindClinicSessionAsync(string token, CancellationToken ct = default) =>
            FindAsync(_db.AuthSessions.Where(s => s.ClinicProfileId == null), token, ct);

        public Task<AuthSession?> FindProfileSessionAsync(string token, CancellationToken ct = default) =>
            FindAsync(_db.AuthSessions.Where(s => s.ClinicProfileId != null), token, ct);

        private static async Task<AuthSession?> FindAsync(IQueryable<AuthSession> sessions, string token, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(token))
                return null;

            var hash = HashOf(token);
            var now = DateTime.UtcNow;
            var overlapStart = now - RotationOverlap;

            return await sessions.AsNoTracking()
                .Where(s => s.ExpiresAtUtc > now
                    && (s.TokenHash == hash
                        || (s.PreviousTokenHash == hash && s.RotatedAtUtc > overlapStart)))
                .FirstOrDefaultAsync(ct);
        }

        public async Task<string?> RotateAsync(AuthSession session, string token, CancellationToken ct = default)
        {
            var hash = HashOf(token);
            // Derived from the current token rather than random, so every caller that
            // holds the same token moves on to the same next one.
            var next = _tokens.DeriveNextRefreshToken(token);

            // Another tab already replaced it.
            if (session.TokenHash != hash)
                return next;

            // Just issued: replacing it again would leave a tab that still holds the one
            // before it two steps behind.
            var now = DateTime.UtcNow;
            if (session.RotatedAtUtc > now - RotationOverlap)
                return token;

            var nextHash = HashOf(next);
            var expiresAt = now + session.Lifetime;
            var rotated = await _db.AuthSessions
                .Where(s => s.AuthSessionId == session.AuthSessionId && s.TokenHash == hash)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(s => s.TokenHash, nextHash)
                    .SetProperty(s => s.PreviousTokenHash, hash)
                    .SetProperty(s => s.RotatedAtUtc, now)
                    .SetProperty(s => s.ExpiresAtUtc, expiresAt), ct);
            if (rotated == 1)
                return next;

            // Either another tab got there first, or the session was signed out.
            var replaced = await _db.AuthSessions
                .AnyAsync(s => s.AuthSessionId == session.AuthSessionId && s.TokenHash == nextHash, ct);
            return replaced ? next : null;
        }

        public Task EndAsync(AuthSession session, CancellationToken ct = default) =>
            _db.AuthSessions
                .Where(s => s.AuthSessionId == session.AuthSessionId)
                .ExecuteDeleteAsync(ct);

        public Task EndAllAsync(Guid userId, Guid? exceptSessionId = null, CancellationToken ct = default) =>
            _db.AuthSessions
                .Where(s => s.ApplicationUserId == userId && s.AuthSessionId != exceptSessionId)
                .ExecuteDeleteAsync(ct);

        // Plain SHA-256 is enough: the tokens are 256 random bits, not something to guess.
        private static string HashOf(string token) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }
}
