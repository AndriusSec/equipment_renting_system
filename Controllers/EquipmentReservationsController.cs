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
[Route("api/equipment/{equipmentId:int}/reservations")]
[Authorize(Roles = UserRoles.User + "," + UserRoles.Manager + "," + UserRoles.Admin)]
public class EquipmentReservationsController : ControllerBase
{
    private readonly PROJEKTASContext _context;
    private readonly UserManager<User> _users;

    public EquipmentReservationsController(PROJEKTASContext context, UserManager<User> users)
    {
        _context = context;
        _users = users;
    }

    [HttpGet]
    public async Task<IActionResult> GetUpcoming(int equipmentId, CancellationToken ct)
    {
        var user = await _users.GetUserAsync(User);
        if (user is null) return Unauthorized();
        if (!await _context.EquipmentItems.AnyAsync(e => e.Id == equipmentId, ct))
            return NotFound(new { message = "Įranga nerasta." });

        var now = DateTimeOffset.UtcNow;
        var slots = await _context.EquipmentReservations.BlockingTime()
            .Where(r => r.EquipmentId == equipmentId && r.EndsAtUtc > now)
            .OrderBy(r => r.StartsAtUtc)
            .Select(r => new
            {
                r.Id,
                r.StartsAtUtc,
                r.EndsAtUtc,
                isMine = r.UserId == user.Id,
                awaitingApproval = r.UserId == user.Id && r.Decision == ReservationDecision.Pending
            })
            .ToListAsync(ct);
        Response.Headers["Cache-Control"] = "no-store";
        return Ok(slots);
    }

    [HttpPost]
    [Authorize(Policy = InventorySetup.ClientOnly)]
    public async Task<IActionResult> Reserve(int equipmentId, ReservationPeriod period,
        [FromServices] LithuanianHolidays holidays, CancellationToken ct)
    {
        var user = await _users.GetUserAsync(User);
        if (user is null) return Unauthorized();

        var start = period.StartsAt.ToUniversalTime();
        var end = period.EndsAt.ToUniversalTime();
        if (end <= start)
            return BadRequest(new { message = "Pabaiga turi būti vėlesnė už pradžią." });

        // Tinklo užklausa vyksta prieš įrangos užrakinimą.
        var pickup = LithuanianHolidays.PickupDate(start);
        bool? closed = start > DateTimeOffset.UtcNow ? await holidays.IsClosedAsync(pickup, ct) : null;

        await using var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        // Per kalendoriaus užklausą administratorius galėjo pakeisti paskyros teises.
        var now = DateTimeOffset.UtcNow;
        if (!await _context.Set<User>().AnyAsync(u => u.Id == user.Id && u.SecurityStamp == user.SecurityStamp &&
                (!u.LockoutEnabled || u.LockoutEnd == null || u.LockoutEnd <= now), ct))
            return Unauthorized();
        // Tos pačios įrangos rezervacijos paeiliui atlieka patikrą ir įrašymą.
        var equipment = await _context.EquipmentItems
            .FromSqlInterpolated($"SELECT * FROM dbo.EquipmentItems WITH (UPDLOCK, HOLDLOCK) WHERE Id = {equipmentId}")
            .AsNoTracking()
            .SingleOrDefaultAsync(ct);
        if (equipment is null) return NotFound(new { message = "Įranga nerasta." });

        var overlap = await _context.EquipmentReservations.BlockingTime().FirstOrDefaultAsync(r =>
            r.EquipmentId == equipmentId &&
            r.StartsAtUtc < end && start < r.EndsAtUtc, ct);
        if (overlap is not null)
        {
            if (overlap.UserId == user.Id && overlap.StartsAtUtc == start && overlap.EndsAtUtc == end)
                return Ok(Receipt(overlap));
            return Conflict(new { message = "Šiuo laiku įranga jau rezervuota." });
        }
        if (start < DateTimeOffset.UtcNow)
            return BadRequest(new { message = "Pasirink būsimą pradžios laiką." });

        if (closed == true)
            return BadRequest(new { message = $"{pickup:yyyy-MM-dd} yra šventinė diena. Pasirinkite kitą įrankio atsiėmimo datą." });
        if (closed == null)
            return StatusCode(503, new { message = "Nepavyko patikrinti atsiėmimo datos. Pabandykite vėliau." });

        var reservation = new EquipmentReservation
        {
            EquipmentId = equipmentId,
            UserId = user.Id,
            StartsAtUtc = start,
            EndsAtUtc = end
        };
        _context.EquipmentReservations.Add(reservation);
        await _context.SaveChangesAsync(ct);
        InventoryEvent.Record(_context, user, "Pateikė prašymą", $"Rezervacija #{reservation.Id} · {equipment.InventoryNumber}");
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return StatusCode(201, Receipt(reservation));
    }

    private static object Receipt(EquipmentReservation reservation) => new
    {
        reservation.Id,
        reservation.StartsAtUtc,
        reservation.EndsAtUtc,
        Decision = reservation.Decision.ToString()
    };

    [HttpDelete("{id:int}")]
    [Authorize(Policy = InventorySetup.ClientOnly)]
    public async Task<IActionResult> Cancel(int equipmentId, int id, CancellationToken ct)
    {
        var user = await _users.GetUserAsync(User);
        if (user is null) return Unauthorized();

        var mine = _context.EquipmentReservations
            .Where(r => r.Id == id && r.EquipmentId == equipmentId && r.UserId == user.Id);
        var now = DateTimeOffset.UtcNow;
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        var changed = await mine.BlockingTime().Where(r => r.EndsAtUtc > now)
            .ExecuteUpdateAsync(update => update.SetProperty(r => r.CancelledAtUtc, (DateTimeOffset?)now), ct);
        if (changed == 1)
        {
            InventoryEvent.Record(_context, user, "Atšaukė rezervaciją", $"Rezervacija #{id}");
            await _context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return NoContent();
        }

        var state = await mine.Select(r => new { r.CancelledAtUtc, r.Decision }).SingleOrDefaultAsync(ct);
        if (state is null) return NotFound(new { message = "Tokia tavo rezervacija nerasta." });
        if (state.CancelledAtUtc.HasValue) return NoContent();
        if (state.Decision == ReservationDecision.Rejected)
            return Conflict(new { message = "Ši rezervacija jau atmesta." });
        return Conflict(new { message = "Rezervacija jau pasibaigė." });
    }
}

public record ReservationPeriod(DateTimeOffset StartsAt, DateTimeOffset EndsAt);
