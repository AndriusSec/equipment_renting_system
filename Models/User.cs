using Microsoft.AspNetCore.Identity;

namespace PROJEKTAS.Models
{
    public class User : IdentityUser
    {
        public string Custom {  get; set; }
    }
}
