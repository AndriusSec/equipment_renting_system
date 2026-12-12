using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using PROJEKTAS.Data;
using PROJEKTAS.ViewModels.Authentication;

namespace PROJEKTAS.Models;

public sealed class InventoryEvent
{
    public long Id { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    [MaxLength(450)] public string ActorId { get; set; } = null!;
    [MaxLength(256)] public string ActorName { get; set; } = null!;
    [MaxLength(120)] public string Action { get; set; } = null!;
    [MaxLength(512)] public string Target { get; set; } = null!;

    public static void Record(PROJEKTASContext db, User actor, string action, string target)
    {
        db.Set<InventoryEvent>().Add(new InventoryEvent
        {
            ActorId = actor.Id,
            ActorName = actor.UserName ?? actor.Id,
            Action = action,
            Target = target.Length <= 512 ? target : target[..512]
        });
    }

    public static void RecordEquipment(PROJEKTASContext db, User actor)
    {
        foreach (var entry in db.ChangeTracker.Entries<Equipment>().ToList())
        {
            var action = entry.State switch
            {
                EntityState.Added => "Pridėjo įrangą",
                EntityState.Modified => "Pakeitė įrangą",
                EntityState.Deleted => "Ištrynė įrangą",
                _ => null
            };
            if (action != null) Record(db, actor, action, entry.Entity.InventoryNumber);
        }
    }
}
