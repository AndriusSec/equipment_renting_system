namespace PROJEKTAS.Models;

public class EquipmentReservation
{
    public int Id { get; set; }
    public int? EquipmentId { get; set; }
    public string UserId { get; set; } = null!;
    public DateTimeOffset StartsAtUtc { get; set; }
    public DateTimeOffset EndsAtUtc { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
    public string? ArchivedEquipmentName { get; set; }
    public string? ArchivedInventoryNumber { get; set; }
}
