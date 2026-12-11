namespace EventFlow.Application.Messages;

public sealed class PendingAttendeeConfirmationEmail
{
    public const string Subject = "Confirm your EventFlow account";

    public Guid Id { get; init; }
    public required string Recipient { get; init; }
    public required string Body { get; init; }
    public DateTime ExpiresAtUtc { get; init; }
    public DateTime AvailableAtUtc { get; init; }
}
