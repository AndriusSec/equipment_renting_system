namespace PROJEKTAS.ViewModels.Authentication
{
    public class AuthResultVM
    {
        public string AccessToken { get; set; } = string.Empty;

        public int SessionId { get; set; }

        public DateTime ExpiresAt { get; set; }

        public IList<string> Roles { get; set; } = new List<string>();
    }
}
