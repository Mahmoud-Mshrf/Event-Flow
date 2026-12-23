using EventFlow.Application.Common.Helpers;
using EventFlow.Application.Common.Interfaces;
using EventFlow.Application.Messages;
using EventFlow.Application.Settings;
using EventFlow.Domain.Common.Results;
using EventFlow.Domain.Identity;
using EventFlow.Domain.Users;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EventFlow.Application.Features.Authentication.Commands.RegisterAttendee;  
public sealed record RegisterAttendeeCommand(
    string Name,
    string Email,
    string PhoneNumber,
    string Password) : IRequest<Result<Success>>;

public sealed class RegisterAttendeeCommandHandler(
    IAppDbContext db,
    IPasswordHasher passwordHasher,
    IOptions<VerificationTokenSettings> tokenSettings) : IRequestHandler<RegisterAttendeeCommand, Result<Success>>
{
    public async Task<Result<Success>> Handle(RegisterAttendeeCommand request, CancellationToken ct)
    {
        var emailExists = await db.Users
            .AnyAsync(u => u.Email == request.Email, ct);

        if (emailExists)
            return UserErrors.EmailAlreadyInUse;

        var passwordHash = passwordHasher.Hash(request.Password);

        var userResult = User.CreateAttendee(
            Guid.NewGuid(),
            request.PhoneNumber,
            request.Name,
            request.Email,
            passwordHash);

        if (userResult.IsError)
            return userResult.TopError;

        var user = userResult.Value;

        var rawCode = OtpGenerator.Generate();
        var codeHash = passwordHasher.Hash(rawCode);
        var hours = tokenSettings.Value.EmailConfirmationExpiryHours;

        var verificationToken = VerificationToken.Create(
            Guid.NewGuid(),
            user.Id,
            VerificationTokenType.EmailConfirmation,
            codeHash,
            validFor: TimeSpan.FromHours(hours));

        var confirmation = new PendingAttendeeConfirmationEmail
        {
            Id = verificationToken.Id,
            Recipient = user.Email,
            Body = $"""
                <h2>Welcome to EventFlow!</h2>
                <p>Please confirm your email address with the code below:</p>
                {EmailHtml.Code(rawCode)}
                <p>This code expires in {hours} hours.</p>
                <p style="color:#6b7280;font-size:13px;">
                    If you didn't create an account, you can ignore this email.
                </p>
                """,
            ExpiresAtUtc = verificationToken.ExpiresAtUtc,
            AvailableAtUtc = DateTime.UtcNow
        };

        await db.Users.AddAsync(user, ct);
        await db.VerificationTokens.AddAsync(verificationToken, ct);
        await db.PendingAttendeeConfirmationEmails.AddAsync(confirmation, ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is SqlException sqlException &&
            (sqlException.Number is 2601 or 2627) &&
            sqlException.Message.Contains("'IX_Users_Email'", StringComparison.Ordinal))
        {
            return UserErrors.EmailAlreadyInUse;
        }

        return Result.Success;
    }

}
