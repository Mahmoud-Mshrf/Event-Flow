using EventFlow.Application.Common.Helpers;
using EventFlow.Domain.Identity;

namespace EventFlow.Application.Messages;

public sealed class PendingAttendeeConfirmationEmail
{
    public const string Subject = "Confirm your EventFlow account";

    public Guid Id { get; init; }
    public required string Recipient { get; init; }
    public required string Body { get; init; }
    public DateTime ExpiresAtUtc { get; init; }
    public DateTime AvailableAtUtc { get; init; }
    public int AttemptCount { get; private set; }

    public VerificationToken VerificationToken { get; private set; } = null!;

    public static PendingAttendeeConfirmationEmail Create(
        VerificationToken token, string recipient, string rawCode, int hours) => new()
    {
        Id = token.Id,
        Recipient = recipient,
        Body = $"""
            <h2>Welcome to EventFlow!</h2>
            <p>Please confirm your email address with the code below:</p>
            {EmailHtml.Code(rawCode)}
            <p>This code expires in {hours} hours.</p>
            <p style="color:#6b7280;font-size:13px;">
                If you didn't create an account, you can ignore this email.
            </p>
            """,
        ExpiresAtUtc = token.ExpiresAtUtc,
        AvailableAtUtc = DateTime.UtcNow
    };
}
