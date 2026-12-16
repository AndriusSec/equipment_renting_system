using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using PROJEKTAS.Data;
using PROJEKTAS.Models;
using PROJEKTAS.ViewModels.Authentication;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Cryptography;
using PROJEKTAS.Services;

namespace PROJEKTAS.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [AllowAnonymous]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public class AuthenticationController : ControllerBase
    {
        private readonly UserManager<User> _userManager;
        private readonly PROJEKTASContext _context;
        private readonly IConfiguration _configuration;

        private const string CookieName = "__Secure-PROJEKTAS.Refresh";
        private const string SessionHeader = "X-Inventory-Session";
        private static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(7);

        public AuthenticationController(UserManager<User> userManager, PROJEKTASContext context,
            IConfiguration configuration)
        {
            _userManager = userManager;
            _context = context;
            _configuration = configuration;
        }

        [HttpPost("register-user")]
        public async Task<IActionResult> Register([FromBody] RegisterVM payload)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest("Please, provide all required fields");
            }

            var userExists = await _userManager.FindByNameAsync(payload.UserName);

            if (userExists != null)
            {
                return BadRequest($"User {payload.UserName} already exists");
            }

            User newUser = new User()
            {
                Email = payload.Email,
                UserName = payload.UserName,
                SecurityStamp = Guid.NewGuid().ToString()
            };

            await using var transaction = await _context.Database.BeginTransactionAsync();

            var createResult = await _userManager.CreateAsync(newUser, payload.Password);

            if (!createResult.Succeeded)
            {
                return BadRequest(createResult.Errors);
            }

            var roleResult = await _userManager.AddToRoleAsync(newUser, UserRoles.User);

            if (!roleResult.Succeeded)
            {
                return Problem(
                    statusCode: StatusCodes.Status500InternalServerError,
                    title: "Nepavyko priskirti naudotojo rolės");
            }

            await transaction.CommitAsync();

            return StatusCode(
                StatusCodes.Status201Created,
                $"User {newUser.UserName} created");
        }

        [EnableRateLimiting("login")]
        [HttpPost("login-user")]
        [Consumes("application/json")]
        public async Task<IActionResult> Login([FromBody] LoginVM payload)
        {
            if (!SameOrigin()) return StatusCode(403);
            if (!ModelState.IsValid)
            {
                return BadRequest("Užpildykite visus privalomus laukus.");
            }

            var user = await _userManager.FindByNameAsync(payload.UserName);

            if (user is null || !await _userManager.CheckInventoryPasswordAsync(user, payload.Password))
            {
                return Unauthorized();
            }

            var secret = NewSecret();
            var now = DateTime.UtcNow;
            var session = new RefreshToken
            {
                UserId = user.Id,
                JwtId = Guid.NewGuid().ToString(),
                DateAdded = now,
                DateExpire = now.Add(SessionLifetime),
                Token = HashRefreshToken(user, secret)
            };
            _context.RefreshTokens.Add(session);
            await _context.SaveChangesAsync();

            var result = await GenerateJwtTokenAsync(user, session.Id, session.JwtId);
            SetCookie(session, secret);
            return Ok(result);
        }

        // Naršyklė siunčia id ir atsitiktinę paslaptį. Vien id prieigos nesuteikia.
        private static string NewSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        private static string HashRefreshToken(User user, string secret)
        {
            // Pasikeitus paskyros saugumo versijai, sena žetono maiša nebetiks.
            var bytes = Encoding.UTF8.GetBytes($"{user.Id}:{user.SecurityStamp}:{secret}");
            return "sha256:" + Convert.ToHexString(SHA256.HashData(bytes));
        }

        private static CookieOptions CookieSettings() => new()
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/api/authentication"
        };

        private void SetCookie(RefreshToken session, string secret)
        {
            var options = CookieSettings();
            // SQL Server datetime2 nesaugo DateTime.Kind. Galiojimo terminas po F5 nesikeičia.
            options.Expires = DateTime.SpecifyKind(session.DateExpire, DateTimeKind.Utc);
            Response.Cookies.Append(CookieName, $"{session.Id}.{secret}", options);
        }

        private bool SameOrigin() =>
            Request.Headers["Sec-Fetch-Site"].ToString() is "" or "same-origin";

        private async Task<RefreshToken?> ReadSessionAsync()
        {
            var parts = Request.Cookies[CookieName]?.Split('.', 2);
            if (parts is not { Length: 2 } || !int.TryParse(parts[0], out var id) ||
                id <= 0 || parts[1].Length != 64) return null;

            var row = await _context.RefreshTokens.AsNoTracking().Include(t => t.User)
                .SingleOrDefaultAsync(t => t.Id == id && !t.IsRevoked && t.DateExpire > DateTime.UtcNow);
            if (row?.User == null || string.IsNullOrEmpty(row.User.SecurityStamp)) return null;

            var hash = HashRefreshToken(row.User, parts[1]);
            return CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(row.Token), Encoding.ASCII.GetBytes(hash)) ? row : null;
        }

        private async Task<AuthResultVM> GenerateJwtTokenAsync(User user, int sessionId, string jwtId)
        {
            var authClaims = new List<Claim>()
            {
                new Claim(ClaimTypes.Name, user.UserName!),
                new Claim(ClaimTypes.NameIdentifier, user.Id),

                // Paskyros saugumo versija
                InventorySecurity.SessionClaim(user),

                new Claim(JwtRegisteredClaimNames.Email, user.Email!),
                new Claim(JwtRegisteredClaimNames.Sub, user.Email!),
                new Claim(InventorySecurity.SessionIdClaim, sessionId.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, jwtId)
            };

            // Į prieigos žetoną visada įtraukiamos dabartinės rolės.
            var userRoles = await _userManager.GetRolesAsync(user);
            foreach (var userRole in userRoles)
            {
                authClaims.Add(new Claim(ClaimTypes.Role, userRole));
            }

            var authSigninKey = new SymmetricSecurityKey(Encoding.ASCII.GetBytes(_configuration["JWT:Secret"]!));

            var token = new JwtSecurityToken(
                issuer: _configuration["JWT:ValidIssuer"],
                audience: _configuration["JWT:ValidAudience"],
                expires: DateTime.UtcNow.AddMinutes(10),
                claims: authClaims,
                signingCredentials: new SigningCredentials(authSigninKey, SecurityAlgorithms.HmacSha256)
                );

            var jwtToken = new JwtSecurityTokenHandler().WriteToken(token);
            return new AuthResultVM
            {
                AccessToken = jwtToken,
                SessionId = sessionId,
                ExpiresAt = token.ValidTo,
                Roles = userRoles
            };
        }

        [HttpPost("refresh-token")]
        public async Task<IActionResult> RefreshToken()
        {
            // Atskira antraštė būtina visoms slapuku tvirtinamoms užklausoms.
            var expected = Request.Headers[SessionHeader].ToString();
            if (!SameOrigin() || string.IsNullOrEmpty(expected)) return StatusCode(403);
            if (expected == "restore" && !Request.Cookies.ContainsKey(CookieName)) return NoContent();

            var session = await ReadSessionAsync();
            if (session == null || await _userManager.IsLockedOutAsync(session.User))
                return Unauthorized();

            // Senas skirtukas negali pakartoti operacijos kitos paskyros vardu.
            if (expected != "restore" && expected != session.Id.ToString()) return Unauthorized();

            var secret = NewSecret();
            var hash = HashRefreshToken(session.User, secret);
            var jwtId = Guid.NewGuid().ToString();
            var result = await GenerateJwtTokenAsync(session.User, session.Id, jwtId);

            // Tik viena užklausa gali pakeisti tą pačią žetono versiją.
            var changed = await _context.RefreshTokens
                .Where(t => t.Id == session.Id && t.Token == session.Token && !t.IsRevoked &&
                    t.DateExpire > DateTime.UtcNow)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(t => t.JwtId, jwtId)
                    .SetProperty(t => t.Token, hash));
            if (changed != 1) return Unauthorized();

            SetCookie(session, secret);
            return Ok(result);
        }

        [HttpPost("logout")]
        public async Task<IActionResult> Logout()
        {
            if (!SameOrigin() || !int.TryParse(Request.Headers[SessionHeader].ToString(), out var id))
                return StatusCode(403);

            var session = await ReadSessionAsync();
            if (session != null && session.Id != id) return Unauthorized();

            // HTTP klientas be slapukų gali atšaukti tik savo galiojančio JWT sesiją.
            var ownerId = session?.UserId;
            if (ownerId == null && User.Identity?.IsAuthenticated == true &&
                User.FindFirst(InventorySecurity.SessionIdClaim)?.Value == id.ToString())
            {
                ownerId = _userManager.GetUserId(User);
            }
            if (ownerId == null) return Unauthorized();

            // Jei žetonas ką tik pasikeitė, vis tiek atšaukiame tą pačią sesiją.
            await _context.RefreshTokens
                .Where(t => t.Id == id && t.UserId == ownerId && !t.IsRevoked)
                .ExecuteUpdateAsync(update => update.SetProperty(t => t.IsRevoked, true));
            Response.Cookies.Delete(CookieName, CookieSettings());
            return NoContent();
        }
    }
}
