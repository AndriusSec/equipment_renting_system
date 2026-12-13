using Microsoft.AspNetCore.Identity;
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

namespace PROJEKTAS.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public class AuthenticationController : ControllerBase
    {
        private readonly UserManager<User> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly PROJEKTASContext _context;
        private readonly IConfiguration _configuration;

        //Refresh tokens
        private readonly TokenValidationParameters _tokenValidationParameters;

        public AuthenticationController(UserManager<User> userManager,
            RoleManager<IdentityRole> roleManager,
            PROJEKTASContext context,
            IConfiguration configuration,
            TokenValidationParameters tokenValidationParameters)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _context = context;
            _configuration = configuration;
            _tokenValidationParameters = tokenValidationParameters;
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
        public async Task<IActionResult> Login([FromBody] LoginVM payload)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest("Užpildykite visus privalomus laukus.");
            }

            var user = await _userManager.FindByNameAsync(payload.UserName);

            // Tikriname, ar naudotojas egzistuoja ir nėra užblokuotas
            if (user == null || await _userManager.IsLockedOutAsync(user))
            {
                return Unauthorized();
            }

            // Tikriname slaptažodį
            if (!await _userManager.CheckPasswordAsync(user, payload.Password))
            {
                return Unauthorized();
            }

            // Generuojame JWT žetoną
            var tokenValue = await GenerateJwtTokenAsync(user, "");

            return Ok(tokenValue);
        }

        private static string HashRefreshToken(string token)
        {
            var bytes = Encoding.Unicode.GetBytes(token);
            var hash = SHA256.HashData(bytes);
            return "sha256:" + Convert.ToHexString(hash);
        }

        private async Task<AuthResultVM> GenerateJwtTokenAsync(User user, string existingRefreshToken)
        {
            var authClaims = new List<Claim>()
            {
                new Claim(ClaimTypes.Name, user.UserName),
                new Claim(ClaimTypes.NameIdentifier, user.Id),

                // Paskyros saugumo versija
                PROJEKTAS.Services.InventorySecurity.SessionClaim(user),

                new Claim(JwtRegisteredClaimNames.Email, user.Email),
                new Claim(JwtRegisteredClaimNames.Sub, user.Email),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            };

            //Add user roles
            var userRoles = await _userManager.GetRolesAsync(user);
            foreach (var userRole in userRoles)
            {
                authClaims.Add(new Claim(ClaimTypes.Role, userRole));
            }

            var authSigninKey = new SymmetricSecurityKey(Encoding.ASCII.GetBytes(_configuration["JWT:Secret"]));

            var token = new JwtSecurityToken(
                issuer: _configuration["JWT:ValidIssuer"],
                audience: _configuration["JWT:ValidAudience"],
                expires: DateTime.UtcNow.AddMinutes(10),
                claims: authClaims,
                signingCredentials: new SigningCredentials(authSigninKey, SecurityAlgorithms.HmacSha256)
                );

            var jwtToken = new JwtSecurityTokenHandler().WriteToken(token);
            var clientRefreshToken = existingRefreshToken;

            if (string.IsNullOrEmpty(clientRefreshToken))
            {
                clientRefreshToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                var now = DateTime.UtcNow;

                _context.RefreshTokens.Add(new RefreshToken
                {
                    JwtId = token.Id,
                    UserId = user.Id,
                    IsRevoked = false,
                    DateAdded = now,
                    DateExpire = now.AddMonths(6),
                    Token = HashRefreshToken(clientRefreshToken)
                });

                await _context.SaveChangesAsync();
            }

            return new AuthResultVM
            {
                AccessToken = jwtToken,
                RefreshToken = clientRefreshToken,
                ExpiresAt = token.ValidTo,
                Roles = userRoles
            };
        }

        [HttpPost("refresh-token")]
        public async Task<IActionResult> RefreshToken([FromBody] TokenRequestVM payload)
        {
            var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };

            if (string.IsNullOrWhiteSpace(payload.RefreshToken) ||
                !handler.CanReadToken(payload.AccessToken))
            {
                return BadRequest("Reikalinga žetonų pora");
            }

            // Tik šiam veiksmui priimame JWT, kurio galiojimas jau pasibaigė.
            var parameters = _tokenValidationParameters.Clone();
            parameters.ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 };
            parameters.LifetimeValidator = (notBefore, expires, _, _) =>
                expires.HasValue &&
                expires.Value <= DateTime.UtcNow &&
                (!notBefore.HasValue || notBefore.Value <= expires.Value);

            ClaimsPrincipal principal;
            try
            {
                principal = handler.ValidateToken(payload.AccessToken, parameters, out _);
            }
            catch (SecurityTokenException)
            {
                return Unauthorized();
            }
            catch (ArgumentException)
            {
                return BadRequest("Netinkamas JWT formatas");
            }

            var userId = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            var oldJwtId = principal.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;

            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(oldJwtId))
            {
                return Unauthorized();
            }

            var submittedHash = HashRefreshToken(payload.RefreshToken);

            var activeToken = _context.RefreshTokens.Where(token =>
                token.UserId == userId &&
                token.JwtId == oldJwtId &&
                token.Token == submittedHash &&
                !token.IsRevoked &&
                token.DateExpire > DateTime.UtcNow);

            if (!await activeToken.AnyAsync())
            {
                return Unauthorized();
            }

            var user = await _userManager.FindByIdAsync(userId);

            // Tikriname, ar naudotojas egzistuoja,
            // nėra užblokuotas ir jo saugumo versija nepasikeitė
            if (user is null ||
                await _userManager.IsLockedOutAsync(user) ||
                !PROJEKTAS.Services.InventorySecurity.IsCurrent(principal, user))
            {
                return Unauthorized();
            }

            var randomBytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
            var newRefreshToken = Convert.ToHexString(randomBytes);
            var result = await GenerateJwtTokenAsync(user, newRefreshToken);
            var newJwtId = handler.ReadJwtToken(result.AccessToken).Id;
            var newRefreshHash = HashRefreshToken(newRefreshToken);

            var updatedRows = await activeToken.ExecuteUpdateAsync(update => update
                .SetProperty(token => token.JwtId, newJwtId)
                .SetProperty(token => token.Token, newRefreshHash));

            if (updatedRows != 1)
            {
                return Unauthorized();
            }

            return Ok(result);
        }

        [HttpPost("logout")]
        public async Task<IActionResult> Logout([FromBody] LogoutVM payload)
        {
            var submittedHash = HashRefreshToken(payload.RefreshToken);

            await _context.RefreshTokens
                .Where(token => token.Token == submittedHash && !token.IsRevoked)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(token => token.IsRevoked, true));

            return NoContent();
        }
    }
}
