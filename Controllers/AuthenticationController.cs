using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using PROJEKTAS.Data;
using PROJEKTAS.Models;
using PROJEKTAS.ViewModels.Authentication;

namespace PROJEKTAS.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class AuthenticationController : ControllerBase
    {
        private readonly UserManager<User> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly PROJEKTASContext _context;
        private readonly IConfiguration _configuration;


        public AuthenticationController(UserManager<User> userManager, 
            RoleManager<IdentityRole> roleManager,
            PROJEKTASContext context,
            IConfiguration configuration)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _context = context;
            _configuration = configuration;
        }

        [HttpPost("register-user")]
        public async Task<IActionResult> Register([FromBody]RegisterVM payload)
        {
            var userExists = await _userManager.FindByNameAsync(payload.UserName);

            if(userExists != null)
            {
                return BadRequest($"User {payload.UserName} already exists");
            }

            User newUser = new User()
            {
                Email = payload.Email,
                UserName = payload.UserName,
                SecurityStamp = Guid.NewGuid().ToString()
            };

            var result = await _userManager.CreateAsync(newUser, payload.Password);

            if (!result.Succeeded)
            {
                return BadRequest("user could not be created");
            }

            return Created(nameof(Register), $"User {payload.UserName} is created");
        }

    }
}
