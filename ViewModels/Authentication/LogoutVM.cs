using System.ComponentModel.DataAnnotations;

namespace PROJEKTAS.ViewModels.Authentication
{
    public class LogoutVM
    {
        [Required]
        public string RefreshToken { get; set; } = string.Empty;
    }
}