using System.ComponentModel.DataAnnotations;

namespace gym.Data.Dtos
{
    public class LoginDto
    {
        [Required]
        public string Username { get; set; }
        [Required, MinLength(6)]
        public string Password { get; set; }
    }

    public class LoginResponseDto
    {
        public string AccessToken { get; set; }
        public string UserId { get; set; }
        public string FullName { get; set; }
        public string Username { get; set; }
        public DateTime ExpiresAtUtc { get; set; }
        public IList<string> Roles { get; set; }
                    = new List<string>();
    }
}
