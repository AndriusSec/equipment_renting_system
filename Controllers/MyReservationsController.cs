using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PROJEKTAS.Data;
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
    public async Task<IActionResult> GetMine(CancellationToken cancellationToken)
    {
        var user = await _users.GetUserAsync(User);
        if (user is null) return Unauthorized();

        var reservations = await (
            from reservation in _context.EquipmentReservations
            join item in _context.EquipmentItems on reservation.EquipmentId equals (int?)item.Id into equipmentGroup
            from equipment in equipmentGroup.DefaultIfEmpty()
            where reservation.UserId == user.Id
            orderby reservation.StartsAtUtc descending, reservation.Id descending
            select new
            {
                reservation.Id,
                reservation.EquipmentId,
                EquipmentName = equipment == null ? reservation.ArchivedEquipmentName : equipment.Name,
                InventoryNumber = equipment == null ? reservation.ArchivedInventoryNumber : equipment.InventoryNumber,
                reservation.StartsAtUtc,
                reservation.EndsAtUtc,
                reservation.CancelledAtUtc
            }
        ).ToListAsync(cancellationToken);

        Response.Headers["Cache-Control"] = "no-store";
        return Ok(reservations);
    }
}
