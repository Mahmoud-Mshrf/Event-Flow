using EventFlow.Application.Common.Interfaces;
using EventFlow.Application.Messages;
using EventFlow.Application.Settings;
using EventFlow.Domain.Identity;
using EventFlow.Infrastructure.Data;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.BackgroundJobs;

public sealed class AttendeeConfirmationEmailJob(
    IServiceScopeFactory scopeFactory,
    ILogger<AttendeeConfirmationEmailJob> logger,
    IOptions<VerificationTokenSettings> tokenSettings) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);
        do
        {
            try
            {
                await PublishPendingAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Could not process pending attendee confirmation emails.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task PublishPendingAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        var publisher = scope.ServiceProvider.GetRequiredService<IPublishEndpoint>();
        var emails = db.PendingAttendeeConfirmationEmails;
        var now = DateTime.UtcNow;
        var settings = tokenSettings.Value;
        var cutoff = DateTimeOffset.UtcNow.AddHours(-settings.UnconfirmedAttendeeRetentionHours);
        var maxAttempts = settings.MaxConfirmationEmailPublishAttempts;

        var confirmationTokens = db.VerificationTokens
            .Where(token => token.Type == VerificationTokenType.EmailConfirmation);

        // Delete only unconfirmed attendee accounts that have no business records.
        // Token and outbox rows are removed by database cascade.
        var deleted = await db.EligibleForDeletion()
            .Where(user =>
                (user.CreatedAtUtc <= cutoff &&
                    !confirmationTokens.Any(token => token.UserId == user.Id &&
                        !token.Used && token.ExpiresAtUtc > now))
                || emails.Any(email =>
                    email.VerificationToken.UserId == user.Id &&
                    email.AttemptCount >= maxAttempts &&
                    email.AvailableAtUtc <= now &&
                    !email.VerificationToken.Used &&
                    !confirmationTokens.Any(token => token.UserId == user.Id &&
                        token.CreatedAtUtc > email.VerificationToken.CreatedAtUtc)))
            .ExecuteDeleteAsync(ct);

        if (deleted > 0)
            logger.LogInformation("Deleted {Count} unconfirmed attendee accounts.", deleted);

        await emails.Where(email => email.ExpiresAtUtc <= now ||
                email.VerificationToken.Used ||
                email.VerificationToken.User.EmailConfirmed ||
                confirmationTokens.Any(token => token.UserId == email.VerificationToken.UserId &&
                    token.CreatedAtUtc > email.VerificationToken.CreatedAtUtc))
            .ExecuteDeleteAsync(ct);

        var pending = await emails.AsNoTracking()
            .Where(email => email.AvailableAtUtc <= now && email.ExpiresAtUtc > now &&
                email.AttemptCount < maxAttempts)
            .OrderBy(email => email.AvailableAtUtc)
            .Take(20)
            .ToListAsync(ct);

        foreach (var email in pending)
        {
            now = DateTime.UtcNow;
            var leaseUntil = now + LeaseDuration;

            // Claim atomically so multiple API instances can run this worker.
            var claimed = await emails
                .Where(row => row.Id == email.Id && row.AvailableAtUtc <= now &&
                    row.ExpiresAtUtc > now && row.AttemptCount < maxAttempts &&
                    !row.VerificationToken.Used && !row.VerificationToken.User.EmailConfirmed &&
                    !confirmationTokens.Any(token => token.UserId == row.VerificationToken.UserId &&
                        token.CreatedAtUtc > row.VerificationToken.CreatedAtUtc))
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.AvailableAtUtc, leaseUntil), ct);

            if (claimed == 0)
                continue;

            using var publishCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
            publishCancellation.CancelAfter(PublishTimeout);

            try
            {
                await publisher.Publish(new EmailMessage
                {
                    To = email.Recipient,
                    Subject = PendingAttendeeConfirmationEmail.Subject,
                    Body = email.Body,
                    IsHtml = true,
                    AttendeeConfirmationTokenId = email.Id
                }, context =>
                {
                    context.MessageId = email.Id;
                    context.TimeToLive = email.ExpiresAtUtc - now;
                }, publishCancellation.Token);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                await emails.Where(row => row.Id == email.Id && row.AvailableAtUtc == leaseUntil)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(row => row.AttemptCount, row => row.AttemptCount + 1)
                        .SetProperty(row => row.AvailableAtUtc,
                            email.AttemptCount + 1 >= maxAttempts ? DateTime.UtcNow : leaseUntil), ct);

                logger.LogWarning(ex, "Could not publish confirmation email {MessageId}. Attempt {Attempt} of {MaxAttempts}.",
                    email.Id, email.AttemptCount + 1, maxAttempts);
                continue;
            }

            await emails.Where(row => row.Id == email.Id && row.AvailableAtUtc == leaseUntil)
                .ExecuteDeleteAsync(ct);
        }
    }
}
