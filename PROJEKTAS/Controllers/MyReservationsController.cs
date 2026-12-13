using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PROJEKTAS.Data;
using PROJEKTAS.Services;
using PROJEKTAS.Models;
using PROJEKTAS.ViewModels.Authentication;

namespace PROJEKTAS.Controllers;

[ApiController]
[Route("api/reservations")]
[Authorize(Roles = UserRoles.User + "," + UserRoles.Manager + "," + UserRoles.Admin)]
public class MyReservationsController : ControllerBase
{
    private readonly PROJEKTASContext _context;
    private readonly UserManager<User> _users;

    public MyReservationsController(PROJEKTASContext context, UserManager<User> users)
    {
        _context = context;
        _users = users;
    }

    [HttpGet("mine")]
    [Authorize(Policy = InventorySetup.ClientOnly)]
    public Task<IActionResult> GetMine(CancellationToken ct) => ListReservations(false, ct);

    [HttpGet("all")]
    [Authorize(Roles = UserRoles.Manager + "," + UserRoles.Admin)]
    public Task<IActionResult> GetAll(CancellationToken ct) => ListReservations(true, ct);

    private async Task<IActionResult> ListReservations(bool forManager, CancellationToken ct)
    {
        var user = await _users.GetUserAsync(User);
        if (user is null) return Unauthorized();

        var query = _context.EquipmentReservations.AsNoTracking();
        if (!forManager)
            query = query.Where(r => r.UserId == user.Id);

        var reservations = await (
            from reservation in query
            join owner in _context.Set<User>() on reservation.UserId equals owner.Id
            join item in _context.EquipmentItems on reservation.EquipmentId equals (int?)item.Id into equipmentGroup
            from equipment in equipmentGroup.DefaultIfEmpty()
            orderby reservation.StartsAtUtc descending, reservation.Id descending
            select new
            {
                reservation.Id,
                reservation.EquipmentId,
                EquipmentName = equipment == null ? reservation.ArchivedEquipmentName : equipment.Name,
                InventoryNumber = equipment == null ? reservation.ArchivedInventoryNumber : equipment.InventoryNumber,
                UserName = forManager ? owner.UserName : null,
                IsMine = reservation.UserId == user.Id,
                reservation.StartsAtUtc,
                reservation.EndsAtUtc,
                Decision = reservation.Decision.ToString(),
                reservation.DecidedAtUtc,
                reservation.CancelledAtUtc
            }
        ).ToListAsync(ct);

        Response.Headers["Cache-Control"] = "no-store";
        return Ok(reservations);
    }

    [HttpPost("{id:int}/approve")]
    [Authorize(Roles = UserRoles.Manager + "," + UserRoles.Admin)]
    public Task<IActionResult> Approve(int id, CancellationToken ct) =>
        Decide(id, ReservationDecision.Approved, ct);

    [HttpPost("{id:int}/reject")]
    [Authorize(Roles = UserRoles.Manager + "," + UserRoles.Admin)]
    public Task<IActionResult> Reject(int id, CancellationToken ct) =>
        Decide(id, ReservationDecision.Rejected, ct);

    private async Task<IActionResult> Decide(int id, ReservationDecision decision, CancellationToken ct)
    {
        var manager = await _users.GetUserAsync(User);
        if (manager is null) return Unauthorized();

        var now = DateTimeOffset.UtcNow;
        var target = _context.EquipmentReservations.Where(r => r.Id == id);
        // Patikra ir sprendimas vykdomi viena SQL komanda. Pirmas sprendimas lieka galioti.
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        var changed = await target
            .Where(r => r.UserId != manager.Id && r.EquipmentId != null &&
                        r.Decision == ReservationDecision.Pending &&
                        r.CancelledAtUtc == null && r.EndsAtUtc > now)
            .ExecuteUpdateAsync(update => update
                .SetProperty(r => r.Decision, decision)
                .SetProperty(r => r.DecidedAtUtc, (DateTimeOffset?)now)
                .SetProperty(r => r.DecidedByUserId, manager.Id), ct);
        if (changed == 1)
        {
            var action = decision == ReservationDecision.Approved ? "Patvirtino rezervaciją" : "Atmetė rezervaciją";
            InventoryEvent.Record(_context, manager, action, $"Rezervacija #{id}");
            await _context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return NoContent();
        }

        var current = await target.Select(r => new
        {
            r.UserId,
            r.CancelledAtUtc,
            r.Decision,
            r.DecidedByUserId
        }).SingleOrDefaultAsync(ct);

        if (current is null) return NotFound(new { message = "Rezervacija nerasta." });
        if (current.UserId == manager.Id) return Forbid();
        if (current.CancelledAtUtc.HasValue)
            return Conflict(new { message = "Naudotojas jau atšaukė rezervaciją." });
        if (current.Decision == decision && current.DecidedByUserId == manager.Id)
            return NoContent();
        if (current.Decision != ReservationDecision.Pending)
            return Conflict(new { message = "Dėl šios rezervacijos jau priimtas sprendimas." });
        return Conflict(new { message = "Šios rezervacijos laikas jau praėjo." });
    }
}
