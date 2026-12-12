using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PROJEKTAS.Data;
using PROJEKTAS.Models;
using PROJEKTAS.ViewModels.Authentication;

namespace PROJEKTAS.Services;

public static class InventorySecurity
{
    public const string VersionClaim = "inventory_version";

    // Po rolės arba blokavimo pakeitimo senos prieigos teisės nebegalioja.
    public static Claim SessionClaim(User user)
    {
        if (string.IsNullOrEmpty(user.SecurityStamp))
            throw new InvalidOperationException("Paskyrai trūksta Identity SecurityStamp.");
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(user.SecurityStamp));
        return new Claim(VersionClaim, Convert.ToHexString(digest));
    }

    public static bool IsCurrent(ClaimsPrincipal principal, User actor) =>
        !string.IsNullOrEmpty(actor.SecurityStamp) && principal.HasClaim(VersionClaim, SessionClaim(actor).Value);

    public static async Task<bool> CheckInventoryPasswordAsync(
        this UserManager<User> users, User user, string password)
    {
        if (user == null || await users.IsLockedOutAsync(user)) return false;
        if (!user.LockoutEnabled && !(await users.SetLockoutEnabledAsync(user, true)).Succeeded)
            return false;
        if (!await users.CheckPasswordAsync(user, password))
        {
            await users.AccessFailedAsync(user);
            return false;
        }
        var result = await users.ResetAccessFailedCountAsync(user);
        return result.Succeeded;
    }
}

public sealed class InventoryAccessFilter : IAsyncActionFilter
{
    private readonly PROJEKTASContext _db;
    private readonly UserManager<User> _users;

    public InventoryAccessFilter(PROJEKTASContext db, UserManager<User> users)
    {
        _db = db;
        _users = users;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        if (http.User.Identity?.IsAuthenticated != true ||
            http.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() != null)
        {
            await next();
            return;
        }

        var actor = await _users.GetUserAsync(http.User);
        if (actor == null || await _users.IsLockedOutAsync(actor) || !InventorySecurity.IsCurrent(http.User, actor))
        {
            context.Result = new UnauthorizedResult();
            return;
        }

        // Įrangos pakeitimas ir jo istorija įrašomi tuo pačiu SaveChanges iškvietimu.
        void OnSaving(object? sender, Microsoft.EntityFrameworkCore.SavingChangesEventArgs args) =>
            InventoryEvent.RecordEquipment(_db, actor);

        _db.SavingChanges += OnSaving;
        try
        {
            await next();
        }
        finally
        {
            _db.SavingChanges -= OnSaving;
        }
    }
}
