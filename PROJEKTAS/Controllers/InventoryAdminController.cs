using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PROJEKTAS.Data;
using PROJEKTAS.Models;
using PROJEKTAS.Services;
using PROJEKTAS.ViewModels.Authentication;

namespace PROJEKTAS.Controllers;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[Route("api/admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InventoryAdminController : ControllerBase
{
    private static readonly string[] Roles = { UserRoles.User, UserRoles.Manager, UserRoles.Admin };
    private readonly PROJEKTASContext _db;
    private readonly UserManager<User> _users;

    public InventoryAdminController(PROJEKTASContext db, UserManager<User> users)
    {
        _db = db;
        _users = users;
    }

    [HttpGet("users")]
    public async Task<IActionResult> ListUsers(CancellationToken ct)
    {
        var myId = _users.GetUserId(User);
        if (myId == null) return Unauthorized();
        var rows = await _users.Users.AsNoTracking().OrderBy(u => u.UserName)
            .Select(u => new { u.Id, u.UserName, u.LockoutEnabled, u.LockoutEnd, u.ConcurrencyStamp })
            .ToListAsync(ct);
        var memberships = new Dictionary<string, List<string>>();
        foreach (var role in Roles)
        {
            foreach (var user in await _users.GetUsersInRoleAsync(role))
            {
                if (!memberships.TryGetValue(user.Id, out var names))
                    memberships[user.Id] = names = new List<string>();
                names.Add(role);
            }
        }
        var now = DateTimeOffset.UtcNow;
        return Ok(rows.Select(row => new
        {
            row.Id,
            row.UserName,
            Version = row.ConcurrencyStamp,
            IsSelf = row.Id == myId,
            Roles = memberships.GetValueOrDefault(row.Id) ?? new List<string>(),
            Locked = row.LockoutEnabled && row.LockoutEnd > now,
            LockedUntil = row.LockoutEnabled && row.LockoutEnd > now && row.LockoutEnd != DateTimeOffset.MaxValue
                ? row.LockoutEnd : null
        }));
    }

    public sealed record AccountChange(string Version, string? Role, bool? Locked);

    [HttpPatch("users/{id}")]
    public async Task<IActionResult> ChangeUser(string id, AccountChange change, CancellationToken ct)
    {
        if (!HttpContext.Items.ContainsKey(typeof(InventoryAccessFilter)))
            return StatusCode(503, new { message = "Nepaleista paskyrų būsenos patikra. Patikrinkite Program.cs." });
        bool changingRole = change.Role != null;
        if (changingRole == change.Locked.HasValue || (change.Role != null && !Roles.Contains(change.Role)))
            return BadRequest(new { message = "Pasirinkite vieną veiksmą ir leistiną rolę." });

        var actorId = _users.GetUserId(User);
        if (string.IsNullOrEmpty(actorId)) return Unauthorized();
        if (id == actorId) return Forbid();

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        // Du administratoriai gali tuo pačiu metu bandyti keisti vienas kito teises.
        var status = new Microsoft.Data.SqlClient.SqlParameter("@result", SqlDbType.Int)
        {
            Direction = ParameterDirection.Output
        };
        await _db.Database.ExecuteSqlRawAsync(@"
            EXEC @result = sys.sp_getapplock @Resource = N'InventoryAccountChanges',
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000;",
            new object[] { status }, ct);
        if (status.Value is not int code || code < 0) return UpdateConflict();
        var actor = await _db.Set<User>().AsNoTracking().SingleOrDefaultAsync(u => u.Id == actorId, ct);
        if (actor == null || !InventorySecurity.IsCurrent(User, actor) ||
            await _users.IsLockedOutAsync(actor) || !await _users.IsInRoleAsync(actor, UserRoles.Admin))
            return Forbid();

        var target = await _users.FindByIdAsync(id);
        if (target == null) return NotFound(new { message = "Paskyra nerasta." });
        if (target.Id == actor.Id) return Forbid();
        if (target.ConcurrencyStamp != change.Version)
            return Conflict(new { message = "Paskyra jau pasikeitė. Atnaujinkite sąrašą." });

        string action;
        if (change.Role != null)
        {
            var current = await _users.GetRolesAsync(target);
            if (current.Any(role => !Roles.Contains(role)))
                return Conflict(new { message = "Paskyra turi papildomų rolių. Patikrinkite jas atskirai." });
            if (current.Count == 1 && current[0] == change.Role) return NoContent();
            if (change.Role != UserRoles.User && current.Contains(UserRoles.User) &&
                await _db.EquipmentReservations.BlockingTime()
                    .AnyAsync(r => r.UserId == target.Id && r.EndsAtUtc > DateTimeOffset.UtcNow, ct))
                return Conflict(new { message = "Paskyra turi galiojančių rezervacijų. Pirmiausia jas užbaikite arba atšaukite." });

            if (current.Count > 0 && !(await _users.RemoveFromRolesAsync(target, current)).Succeeded)
                return UpdateConflict();
            if (!(await _users.AddToRoleAsync(target, change.Role)).Succeeded) return UpdateConflict();
            action = $"Pakeitė rolę ({string.Join(", ", current)} → {change.Role})";
        }
        else
        {
            bool block = change.Locked == true;
            if (block && target.LockoutEnabled && target.LockoutEnd == DateTimeOffset.MaxValue)
                return NoContent();
            if (!block && !await _users.IsLockedOutAsync(target)) return NoContent();
            if (!target.LockoutEnabled && !(await _users.SetLockoutEnabledAsync(target, true)).Succeeded)
                return UpdateConflict();
            if (!(await _users.SetLockoutEndDateAsync(target, block ? DateTimeOffset.MaxValue : null)).Succeeded)
                return UpdateConflict();
            if (!(await _users.ResetAccessFailedCountAsync(target)).Succeeded) return UpdateConflict();
            action = block ? "Užblokavo paskyrą" : "Atblokavo paskyrą";
        }

        if (!(await _users.UpdateSecurityStampAsync(target)).Succeeded) return UpdateConflict();
        try
        {
            await _db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE dbo.RefreshTokens SET IsRevoked = 1 WHERE UserId = {target.Id} AND IsRevoked = 0", ct);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 207 or 208)
        {
            // Be žetonų atšaukimo transakcijos nepatvirtiname.
            return StatusCode(503, new { message = "Nepavyko atšaukti sesijų. Patikrinkite RefreshTokens lentelės stulpelius. Pakeitimas neišsaugotas." });
        }
        InventoryEvent.Record(_db, actor, action, target.UserName ?? target.Id);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoContent();
    }

    private IActionResult UpdateConflict() =>
        Conflict(new { message = "Nepavyko pakeisti paskyros. Atnaujinkite sąrašą ir bandykite dar kartą." });

    [HttpGet("events")]
    public async Task<IActionResult> Events(CancellationToken ct)
    {
        if (!InventoryEvent.IsConfigured(_db))
            return Ok(Array.Empty<object>());
        var events = await _db.Set<InventoryEvent>().AsNoTracking().OrderByDescending(e => e.Id)
            .Take(100).Select(e => new { e.CreatedAtUtc, e.ActorName, e.Action, e.Target })
            .ToListAsync(ct);
        return Ok(events);
    }
}
