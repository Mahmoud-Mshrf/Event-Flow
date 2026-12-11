using EventFlow.Application.Common.Interfaces;
using EventFlow.Application.Messages;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EventFlow.Infrastructure.BackgroundJobs;

public sealed class AttendeeConfirmationEmailJob(
    IServiceScopeFactory scopeFactory,
    ILogger<AttendeeConfirmationEmailJob> logger) : BackgroundService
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

        await emails.Where(email => email.ExpiresAtUtc <= now).ExecuteDeleteAsync(ct);

        var pending = await emails.AsNoTracking()
            .Where(email => email.AvailableAtUtc <= now && email.ExpiresAtUtc > now)
            .OrderBy(email => email.AvailableAtUtc)
            .Take(20)
            .ToListAsync(ct);

        foreach (var email in pending)
        {
            now = DateTime.UtcNow;
            var leaseUntil = now + LeaseDuration;

            // Claim atomically so multiple API instances can run this worker.
            var claimed = await emails
                .Where(row => row.Id == email.Id && row.AvailableAtUtc <= now && row.ExpiresAtUtc > now)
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
                    IsHtml = true
                }, context =>
                {
                    context.MessageId = email.Id;
                    context.TimeToLive = email.ExpiresAtUtc - now;
                }, publishCancellation.Token);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Could not publish confirmation email {MessageId}. It will be retried.", email.Id);
                continue;
            }

            await emails.Where(row => row.Id == email.Id && row.AvailableAtUtc == leaseUntil)
                .ExecuteDeleteAsync(ct);
        }
    }
}
