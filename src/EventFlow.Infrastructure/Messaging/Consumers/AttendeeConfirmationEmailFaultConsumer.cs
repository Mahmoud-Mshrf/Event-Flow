using EventFlow.Application.Common.Interfaces;
using EventFlow.Application.Messages;
using EventFlow.Domain.Identity;
using EventFlow.Infrastructure.Data;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EventFlow.Infrastructure.Messaging.Consumers;

public sealed class AttendeeConfirmationEmailFaultConsumer(
    IAppDbContext db,
    ILogger<AttendeeConfirmationEmailFaultConsumer> logger) : IConsumer<Fault<EmailMessage>>
{
    public async Task Consume(ConsumeContext<Fault<EmailMessage>> context)
    {
        if (context.Message.Message.AttendeeConfirmationTokenId is not Guid tokenId)
            return;

        var tokens = db.VerificationTokens
            .Where(token => token.Type == VerificationTokenType.EmailConfirmation);

        // A failure for an older code must not delete a user who requested a newer one.
        var deleted = await db.EligibleForDeletion()
            .Where(user => tokens.Any(token => token.Id == tokenId && token.UserId == user.Id &&
                !token.Used && !tokens.Any(newer => newer.UserId == user.Id &&
                    newer.CreatedAtUtc > token.CreatedAtUtc)))
            .ExecuteDeleteAsync(context.CancellationToken);

        if (deleted > 0)
            logger.LogInformation("Deleted unconfirmed attendee after confirmation email delivery failed. Token {TokenId}.", tokenId);
    }
}
