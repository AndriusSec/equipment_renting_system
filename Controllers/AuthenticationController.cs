using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Identity.Client;
using Microsoft.IdentityModel.Tokens;
using PROJEKTAS.Data;
using PROJEKTAS.Models;
using PROJEKTAS.ViewModels.Authentication;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.RateLimiting;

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
                return BadRequest("Please, provide all required fields");
            }

            var user = await _userManager.FindByNameAsync(payload.UserName);

            if (user != null && await _userManager.CheckPasswordAsync(user, payload.Password))
            {
                var tokenValue = await GenerateJwtTokenAsync(user, "");

                return Ok(tokenValue);
            }

            return Unauthorized();
        }

        private async Task<AuthResultVM> GenerateJwtTokenAsync(User user, string existingRefreshToken)
        {
            var authClaims = new List<Claim>()
            {
                new Claim(ClaimTypes.Name, user.UserName),
                new Claim(ClaimTypes.NameIdentifier, user.Id),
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
            var refreshToken = new RefreshToken();

            if (string.IsNullOrEmpty(existingRefreshToken))
            {
                refreshToken = new RefreshToken()
                {
                    JwtId = token.Id,
                    IsRevoked = false,
                    UserId = user.Id,
                    DateAdded = DateTime.UtcNow,
                    DateExpire = DateTime.UtcNow.AddMonths(6),
                    Token = Guid.NewGuid().ToString() + "-" + Guid.NewGuid().ToString()
                };

                await _context.AddAsync(refreshToken);
                await _context.SaveChangesAsync();
            }

            var response = new AuthResultVM()
            {
                AccessToken = jwtToken,
                RefreshToken = (string.IsNullOrEmpty(existingRefreshToken)) ? refreshToken.Token : existingRefreshToken,
                ExpiresAt = token.ValidTo,
                Roles = userRoles
            };

            return response;
        }

        [HttpPost("refresh-token")]
        public async Task<IActionResult> RefreshToken([FromBody] TokenRequestVM payload)
        {
            var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };

            if (string.IsNullOrWhiteSpace(payload.RefreshToken) ||
                !handler.CanReadToken(payload.AccessToken))
            {
                return BadRequest("Reikalinga žetonų pora.");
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
                return BadRequest("Netinkamas JWT formatas.");
            }

            var userId = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            var oldJwtId = principal.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;

            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(oldJwtId))
            {
                return Unauthorized();
            }

            var activeToken = _context.RefreshTokens.Where(token =>
                token.UserId == userId &&
                token.JwtId == oldJwtId &&
                token.Token == payload.RefreshToken &&
                !token.IsRevoked &&
                token.DateExpire > DateTime.UtcNow);

            if (!await activeToken.AnyAsync())
            {
                return Unauthorized();
            }

            var user = await _userManager.FindByIdAsync(userId);
            if (user is null)
            {
                return Unauthorized();
            }

            var randomBytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
            var newRefreshToken = Convert.ToHexString(randomBytes);
            var result = await GenerateJwtTokenAsync(user, newRefreshToken);
            var newJwtId = handler.ReadJwtToken(result.AccessToken).Id;

            var updatedRows = await activeToken.ExecuteUpdateAsync(update => update
                .SetProperty(token => token.JwtId, newJwtId)
                .SetProperty(token => token.Token, newRefreshToken));

            if (updatedRows != 1)
            {
                return Unauthorized();
            }

            return Ok(result);
        }

        [HttpPost("logout")]
        public async Task<IActionResult> Logout([FromBody] LogoutVM payload)
        {
            await _context.RefreshTokens
                .Where(token => token.Token == payload.RefreshToken && !token.IsRevoked)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(token => token.IsRevoked, true));

            return NoContent();
        }
    }
}
