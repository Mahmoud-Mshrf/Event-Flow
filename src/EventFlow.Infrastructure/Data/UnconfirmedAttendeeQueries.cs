using EventFlow.Application.Common.Interfaces;
using EventFlow.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Data;

internal static class UnconfirmedAttendeeQueries
{
    public static IQueryable<User> EligibleForDeletion(this IAppDbContext db) =>
        db.Users.Where(user => user.TenantId == null && user.Role == null && !user.EmailConfirmed
            && !db.Orders.IgnoreQueryFilters().Any(order => order.AttendeeId == user.Id)
            && !db.Tickets.IgnoreQueryFilters().Any(ticket => ticket.AttendeeId == user.Id));
}
