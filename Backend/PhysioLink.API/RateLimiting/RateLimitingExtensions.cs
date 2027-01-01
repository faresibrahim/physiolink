using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using PhysioLink.API.Support;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.Profiles;

namespace PhysioLink.API.RateLimiting;

/// <summary>
/// Central configuration for the API's rate limiting. Uses the built-in
/// <c>Microsoft.AspNetCore.RateLimiting</c> middleware (no extra package on .NET 9).
///
/// Two layers:
///   1. A global limiter that caps every request per client, guarding the API
///      against a single noisy client / scraper.
///   2. A stricter named policy (<see cref="AuthPolicy"/>) for the login endpoint
///      to slow credential-stuffing / brute-force attempts.
///
/// Both partition on the client IP — which only makes sense for UNTRUSTED clients
/// that each have their own IP (the Flutter app hitting the API directly). The
/// admin panel is a trusted server-side client: every clinic admin's request comes
/// from the one admin-panel server IP, so IP partitioning would throttle all admins
/// collectively. Such first-party traffic identifies itself with a shared secret
/// header (<see cref="InternalApiKeyHeader"/>) and is exempted entirely.
///
/// IP note: behind a reverse proxy (Railway / Docker) the socket address is the
/// proxy for every request, so we read the client IP from <c>X-Forwarded-For</c>.
/// The header is a chain appended left-to-right as the request crosses each proxy,
/// so the LEFT-most entry is client-supplied and trivially spoofable (rotating it
/// would defeat per-IP limits). We take the RIGHT-most entry instead — the address
/// our own trusted edge (Railway) actually saw and appended — which a forged header
/// can't control. Assumes a single trusted proxy hop in front of the app.
/// </summary>
public static class RateLimitingExtensions
{
    /// <summary>Named policy applied to authentication endpoints (login).</summary>
    public const string AuthPolicy = "auth";

    /// <summary>Named policy applied to the PhysioLink support endpoints.</summary>
    public const string SupportPolicy = "support";

    /// <summary>Named policy for questions to the assistant: per profile, not per IP.</summary>
    public const string AssistantPolicy = "assistant";

    /// <summary>Named policy for reading Sina's answers aloud: per profile, on its own count.</summary>
    public const string AssistantSpeechPolicy = "assistant-speech";

    /// <summary>Header a trusted first-party server sends to bypass rate limiting.</summary>
    public const string InternalApiKeyHeader = "X-Internal-Api-Key";

    /// <param name="internalApiKey">
    /// Shared secret that exempts first-party callers. When null/empty, no caller is
    /// exempt (fail closed) — set INTERNAL_API_KEY in production on both the API and
    /// the admin panel so admin traffic is not IP-throttled.
    /// </param>
    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services, string? internalApiKey)
    {
        services.AddRateLimiter(options =>
        {
            // Return 429 (not the default 503) and tell well-behaved clients when to retry.
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = static (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)retryAfter.TotalSeconds).ToString(NumberFormatInfo.InvariantInfo);
                }

                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                return ValueTask.CompletedTask;
            };

            // Layer 1: global baseline — every request passes through this limiter.
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            {
                if (IsTrustedInternalClient(httpContext, internalApiKey))
                {
                    return RateLimitPartition.GetNoLimiter("internal");
                }

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: GetClientIp(httpContext),
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 100,
                        Window = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    });
            });

            // Layer 2: stricter per-IP limit for login (opt-in via [EnableRateLimiting(AuthPolicy)]).
            options.AddPolicy(AuthPolicy, httpContext =>
            {
                if (IsTrustedInternalClient(httpContext, internalApiKey))
                {
                    return RateLimitPartition.GetNoLimiter("internal");
                }

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: GetClientIp(httpContext),
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    });
            });

            // Support endpoints: 10 a minute in total, not per IP (X-Forwarded-For can be
            // faked), and with no exemption for the internal key. Calls without the right
            // support key are counted apart, so junk requests can't lock support out.
            options.AddPolicy(SupportPolicy, httpContext =>
            {
                var supportKey = httpContext.RequestServices.GetRequiredService<SupportKey>();
                if (!supportKey.IsConfigured)
                {
                    return RateLimitPartition.GetNoLimiter("support-off"); // answers 404
                }

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: supportKey.Matches(httpContext.Request) ? "support" : "support-rejected",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    });
            });

            // Assistant questions: each one can cost several model calls, so a profile gets
            // a few a minute (Assistant:MessagesPerMinutePerProfile). Keyed on the profile,
            // because all panel traffic comes from one IP with the internal key, which
            // doesn't exempt this. Authorization runs first, so only profile tokens get here.
            // The clinic's daily cap is in AssistantController.
            options.AddPolicy(AssistantPolicy, httpContext => PerProfile(httpContext, "profile:", 1));
            // Twice as many: an answer can be played again.
            options.AddPolicy(AssistantSpeechPolicy, httpContext => PerProfile(httpContext, "speech:", 2));

            static RateLimitPartition<string> PerProfile(HttpContext httpContext, string prefix, int times)
            {
                var profileId = httpContext.User.FindFirst(AuthClaims.ProfileId)?.Value;
                if (string.IsNullOrEmpty(profileId))
                {
                    return RateLimitPartition.GetNoLimiter("no-profile");
                }

                var perMinute = httpContext.RequestServices
                    .GetRequiredService<IOptions<AssistantOptions>>().Value.MessagesPerMinutePerProfile;

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: prefix + profileId,
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, perMinute * times),
                        Window = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    });
            }
        });

        return services;
    }

    private static bool IsTrustedInternalClient(HttpContext httpContext, string? internalApiKey)
    {
        if (string.IsNullOrEmpty(internalApiKey))
        {
            return false;
        }

        var provided = httpContext.Request.Headers[InternalApiKeyHeader].FirstOrDefault();
        return provided is not null && string.Equals(provided, internalApiKey, StringComparison.Ordinal);
    }

    private static string GetClientIp(HttpContext httpContext)
    {
        var forwardedFor = httpContext.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(forwardedFor))
        {
            // The chain is client, proxy1, proxy2, … appended left-to-right. The left-most
            // entry is attacker-controlled; the right-most is the one our trusted edge
            // appended (the address it actually observed), so partition on that.
            var last = forwardedFor.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                                   .LastOrDefault();
            if (!string.IsNullOrWhiteSpace(last))
            {
                return last;
            }
        }

        return httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }
}
