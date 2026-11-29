using gym.Data;
using gym.Data.Dtos;
using gym.Data.Models;
using gym.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace gym.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    
    public class AuthController : ControllerBase
    {
        protected readonly AppDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly IJwtTokenService _jwtTokenService;
        private readonly IConfiguration _configuration;

        public AuthController(AppDbContext context, UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager, IJwtTokenService jwtTokenService, IConfiguration configuration)
        {
            _configuration = configuration;
            _context = context;
            _userManager = userManager;
            _signInManager = signInManager;
            _jwtTokenService = jwtTokenService;
        }
        [HttpPost("login")]
        public async Task<IActionResult> Login(
        [FromBody] LoginDto request)
        {
            var user = await _userManager.FindByNameAsync(
            request.Username);
            if (user == null)
            {
                return Unauthorized(new { message = "اسم المستخدم أو كلمة المرور غير صحيحة." });
            }
            if (!user.IsActive)
            {
                return Unauthorized(new
                {
                    message = "هذا الحساب غير نشط."
                });
            }

            var result =
            await _signInManager.CheckPasswordSignInAsync(
                user,
                request.Password,
                lockoutOnFailure: true);

            if (result.IsLockedOut)
            {
                return Unauthorized(new
                {
                    message = "الحساب مؤقتاً غير متوفر."
                });
            }

            if (!result.Succeeded)
            {
                return Unauthorized(new
                {
                    message = "اسم المستخدم أو كلمة المرور غير صحيحة."
                });
            }

            var token =
            await _jwtTokenService.CreateTokenAsync(user);

            var roles = await _userManager.GetRolesAsync(user);

            // نفس المدة اللي التوكن نفسه بيتعمل بيها في JwtTokenService
            var expirationMinutes = _configuration.GetValue("Jwt:ExpirationMinutes", 60);

            return Ok(new LoginResponseDto
            {
                AccessToken = token,
                ExpiresAtUtc = DateTime.UtcNow.AddMinutes(expirationMinutes),
                UserId = user.Id,
                Username = user.UserName!,
                Roles = roles,
            });
        }
        public class ChangePasswordDto
        {
            [Required] public string CurrentPassword { get; set; } = "";
            [Required, MinLength(6)] public string NewPassword { get; set; } = "";
        }

        [HttpPost("change-password")]
        [Authorize]
        public async Task<IActionResult> ChangePassword(ChangePasswordDto dto)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub);
            if (string.IsNullOrEmpty(userId)) return Unauthorized();

            var user = await _userManager.FindByIdAsync(userId);
            if (user == null) return NotFound();

            var result = await _userManager.ChangePasswordAsync(user, dto.CurrentPassword, dto.NewPassword);
            if (!result.Succeeded)
                return BadRequest(new { message = string.Join(", ", result.Errors.Select(e => e.Description)) });

            user.MustChangePassword = false;
            await _userManager.UpdateAsync(user);

            return Ok(new { message = "تم تغيير كلمة السر بنجاح" });
        }
    }
}
