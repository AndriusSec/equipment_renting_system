namespace PROJEKTAS.ViewModels.Authentication
{
    public class AuthResultVM
    {
        public string AccessToken { get; set; }

        public string RefreshToken { get; set; }

        public DateTime ExpiresAt { get; set; }

        public IList<string> Roles { get; set; } = new List<string>();
    }
}
