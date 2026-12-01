using gym.Data;
using gym.Data.Dtos;
using gym.Data.Models;
using gym.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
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
        [EnableRateLimiting("login")]
        public async Task<IActionResult> Login(
        [FromBody] LoginDto request)
        {
            if (string.IsNullOrWhiteSpace(request?.Username) || string.IsNullOrEmpty(request.Password)
                || request.Username.Length > 100 || request.Password.Length > 200)
            {
                return Unauthorized(new { message = "اسم المستخدم أو كلمة المرور غير صحيحة." });
            }

            var user = await _userManager.FindByNameAsync(
            request.Username.Trim());
            if (user == null)
            {
                return Unauthorized(new { message = "اسم المستخدم أو كلمة المرور غير صحيحة." });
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

            // "الحساب غير نشط" بيظهر بس بعد الباسورد الصح — عشان محدش يعرف مين عنده حساب بالتخمين
            if (!user.IsActive)
            {
                return Unauthorized(new
                {
                    message = "هذا الحساب غير نشط."
                });
            }

            user.LastLoginAt = DateTime.UtcNow;
            await _userManager.UpdateAsync(user);

            var token =
            await _jwtTokenService.CreateTokenAsync(user);

            // التوكن بيتحفظ في كوكي HttpOnly (الجافاسكربت ما يقدرش يقراه → أأمن من localStorage)
            // والواجهة بتاخد بيانات الجلسة بس (الاسم/الدور/الصلاحيات/الانتهاء) للعرض
            var session = SetAuthCookie(token);

            return Ok(new
            {
                message = "تم تسجيل الدخول",
                session
            });
        }

        // ===================== الكوكي والجلسة =====================

        public const string CookieName = "gym_auth";

        // في الإنتاج الكوكي دايمًا Secure (بيتبعت على HTTPS بس) حتى لو السيرفر ورا proxy
        private bool UseSecureCookie =>
            Request.IsHttps || !HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment();

        private object SetAuthCookie(string token)
        {
            var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
            Response.Cookies.Append(CookieName, token, new CookieOptions
            {
                HttpOnly = true,
                Secure = UseSecureCookie,
                // الواجهة بتكلم الـ API من نفس الدومين (proxy) → Lax كفاية وبتمنع الـ CSRF من مواقع تانية
                SameSite = SameSiteMode.Lax,
                Path = "/",
                Expires = jwt.ValidTo,
                IsEssential = true
            });
            return SessionFromClaims(jwt.Claims);
        }

        /// <summary>بيانات الجلسة اللي الواجهة محتاجاها (من غير التوكن نفسه)</summary>
        public static object SessionFromClaims(IEnumerable<Claim> claims)
        {
            var list = claims.ToList();
            string? Get(string type) => list.FirstOrDefault(c => c.Type == type)?.Value;
            long.TryParse(Get("exp"), out var exp);
            return new
            {
                Name = Get("name"),
                FullName = Get("fullName"),
                Roles = list.Where(c => c.Type == "role").Select(c => c.Value).ToList(),
                StaffType = Get("staffType"),
                ProfileId = Get("profileId"),
                Permissions = Get("permissions"),
                MustChangePassword = string.Equals(Get("mustChangePassword"), "true", StringComparison.OrdinalIgnoreCase),
                Exp = exp
            };
        }

        // GET api/Auth/session — الواجهة بتتأكد إن الكوكي لسه صالح وبتجدد بياناتها
        [HttpGet("session")]
        [Authorize]
        public IActionResult GetSession() => Ok(SessionFromClaims(User.Claims));

        // POST api/Auth/logout — بيمسح الكوكي
        [HttpPost("logout")]
        [AllowAnonymous]
        public IActionResult Logout()
        {
            Response.Cookies.Delete(CookieName, new CookieOptions
            {
                HttpOnly = true,
                Secure = UseSecureCookie,
                SameSite = SameSiteMode.Lax,
                Path = "/"
            });
            return Ok(new { message = "تم تسجيل الخروج" });
        }
        public class ChangePasswordDto
        {
            [Required] public string CurrentPassword { get; set; } = "";
            [Required, MinLength(8), MaxLength(200)] public string NewPassword { get; set; } = "";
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
            SessionValidator.Invalidate(HttpContext, user.Id);

            // توكن جديد (من غير "لازم يغيّر كلمة السر")
            var token = await _jwtTokenService.CreateTokenAsync(user);
            var session = SetAuthCookie(token);
            return Ok(new { message = "تم تغيير كلمة السر بنجاح", session });
        }
    }
}
