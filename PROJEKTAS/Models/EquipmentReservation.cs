using System.ComponentModel.DataAnnotations;

namespace PROJEKTAS.Models;

public enum ReservationDecision
{
    Approved = 0,
    Pending = 1,
    Rejected = 2
}

public class EquipmentReservation
{
    public int Id { get; set; }
    public int? EquipmentId { get; set; }
    public string UserId { get; set; } = null!;
    public DateTimeOffset StartsAtUtc { get; set; }
    public DateTimeOffset EndsAtUtc { get; set; }
    public ReservationDecision Decision { get; set; } = ReservationDecision.Pending;
    public DateTimeOffset? DecidedAtUtc { get; set; }
    [MaxLength(450)]
    public string? DecidedByUserId { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
    public string? ArchivedEquipmentName { get; set; }
    public string? ArchivedInventoryNumber { get; set; }
}

public static class ReservationQueries
{
    public static IQueryable<EquipmentReservation> BlockingTime(this IQueryable<EquipmentReservation> query)
    {
        return query.Where(r => r.CancelledAtUtc == null && r.Decision != ReservationDecision.Rejected);
    }
}
