using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.Common;
using PhysioLink.Application.Interfaces;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Infrastructure.Assistant;

// Each write is one upsert on (ClinicId, Day), so two questions arriving together can't
// both take the last place under the cap, and the first question of the day makes the row.
// Table and column names as in AssistantUsageConfiguration.
public class AssistantUsageService(
    PhysioLinkDbContext db, ICurrentClinicService current, IOptions<AssistantOptions> options, TimeProvider clock)
    : IAssistantUsage
{
    public async Task<bool> TryCountMessageAsync(CancellationToken ct = default)
    {
        var cap = options.Value.DailyMessagesPerClinic;
        if (cap <= 0 || current.GetCurrentClinicId() is not { } clinicId)
            return false;

        // The update's WHERE leaves the row alone at the cap, and then no row is affected.
        var counted = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "AssistantUsage" ("AssistantUsageId", "ClinicId", "Day", "MessageCount", "InputTokens", "OutputTokens")
            VALUES ({Guid.NewGuid()}, {clinicId}, {Today()}, 1, 0, 0)
            ON CONFLICT ("ClinicId", "Day") DO UPDATE
                SET "MessageCount" = "AssistantUsage"."MessageCount" + 1
                WHERE "AssistantUsage"."MessageCount" < {cap}
            """, ct);

        return counted == 1;
    }

    public async Task<bool> TryCountSpeechAsync(int characters, CancellationToken ct = default)
    {
        var cap = options.Value.DailySpeechCharactersPerClinic;
        // The first of the day makes the row, which the WHERE below doesn't check.
        if (characters > cap || current.GetCurrentClinicId() is not { } clinicId)
            return false;

        var counted = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "AssistantUsage" ("AssistantUsageId", "ClinicId", "Day", "MessageCount", "InputTokens", "OutputTokens", "SpeechCharacters")
            VALUES ({Guid.NewGuid()}, {clinicId}, {Today()}, 0, 0, 0, {characters})
            ON CONFLICT ("ClinicId", "Day") DO UPDATE
                SET "SpeechCharacters" = "AssistantUsage"."SpeechCharacters" + {characters}
                WHERE "AssistantUsage"."SpeechCharacters" + {characters} <= {cap}
            """, ct);

        return counted == 1;
    }

    public async Task AddTokensAsync(TokenUsage usage, CancellationToken ct = default)
    {
        if (current.GetCurrentClinicId() is not { } clinicId)
            return;

        // Usually today's row is there already; after midnight it may not be.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "AssistantUsage" ("AssistantUsageId", "ClinicId", "Day", "MessageCount", "InputTokens", "OutputTokens")
            VALUES ({Guid.NewGuid()}, {clinicId}, {Today()}, 0, {usage.InputTokens}, {usage.OutputTokens})
            ON CONFLICT ("ClinicId", "Day") DO UPDATE
                SET "InputTokens" = "AssistantUsage"."InputTokens" + {usage.InputTokens},
                    "OutputTokens" = "AssistantUsage"."OutputTokens" + {usage.OutputTokens}
            """, ct);
    }

    // The clinic's day, so the cap resets at midnight in the clinic, not in UTC.
    private DateOnly Today() => DateOnly.FromDateTime(ClinicTime.ToLocal(clock.GetUtcNow().UtcDateTime));
}
