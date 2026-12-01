using gym.Data;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

namespace gym.Services
{
    public interface IJwtTokenService
    {
        Task<string> CreateTokenAsync(ApplicationUser user);
    }

    public class JwtTokenService : IJwtTokenService
    {
        private readonly IConfiguration _configuration;
        private readonly AppDbContext _context;   // غيّر الاسم لاسم الـ DbContext عندك
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ITenantContext _tenant;

        public JwtTokenService(
            IConfiguration configuration,
            AppDbContext context,
            UserManager<ApplicationUser> userManager,
            ITenantContext tenant)
        {
            _configuration = configuration;
            _context = context;
            _userManager = userManager;
            _tenant = tenant;
        }

        public async Task<string> CreateTokenAsync(ApplicationUser user)
        {
            var roles = await _userManager.GetRolesAsync(user);
            var mainRole = roles.FirstOrDefault() ?? string.Empty;

            string fullName = string.Empty;
            int? profileId = null;
            string? staffType = null;

            switch (mainRole)
            {
                case AppRoles.Staff:
                    var staff = await _context.Staffs.AsNoTracking()
                        .FirstOrDefaultAsync(s => s.UserId == user.Id);
                    fullName = staff?.FullName ?? string.Empty;
                    profileId = staff?.Id;
                    staffType = staff?.Type.ToString();
                    break;

                case AppRoles.Trainee:
                    var trainee = await _context.Trainees.AsNoTracking()
                        .FirstOrDefaultAsync(t => t.UserId == user.Id);
                    fullName = trainee?.FullName ?? string.Empty;
                    profileId = trainee?.Id;
                    break;

                case AppRoles.Parent:
                    var parent = await _context.Parents.AsNoTracking()
                        .FirstOrDefaultAsync(p => p.UserId == user.Id);
                    fullName = parent?.FullName ?? string.Empty;
                    profileId = parent?.Id;
                    break;
            }

            var claims = new List<Claim>
            {
                new(JwtRegisteredClaimNames.Sub, user.Id),
                new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new("name", user.UserName ?? string.Empty),
                new("fullName", fullName),
                new Claim("mustChangePassword", user.MustChangePassword.ToString()),
                // الجيم اللي التوكن اتعمل له — مينفعش يتستخدم مع جيم تاني
                new Claim("tid", _tenant.Current?.Key ?? "default"),
                // لو الباسورد اتغيرت الـ stamp بيتغير → التوكنات القديمة تتلغي
                new Claim("sst", user.SecurityStamp ?? string.Empty)
            };

            foreach (var r in roles)
                claims.Add(new Claim("role", r));

            if (profileId.HasValue)
                claims.Add(new Claim("profileId", profileId.Value.ToString()));

            if (staffType != null)
            {
                claims.Add(new Claim("staffType", staffType));

                // صلاحيات نوع الموظف دي، كـ JSON واحد: { "Members": "OwnOnly", "Payments": "Denied", ... }
                var permissions = await BuildPermissionsAsync(staffType);
                claims.Add(new Claim("permissions", JsonSerializer.Serialize(permissions)));
            }

            var key = _configuration["Jwt:Key"]
                ?? throw new InvalidOperationException("Jwt:Key is not configured.");
            var issuer = _configuration["Jwt:Issuer"];
            var audience = _configuration["Jwt:Audience"];
            var expirationMinutes =
                int.TryParse(_configuration["Jwt:ExpirationMinutes"], out var m) ? m : 60;

            var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
            var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);

            var token = new JwtSecurityToken(
                issuer: issuer,
                audience: audience,
                claims: claims,
                expires: DateTime.UtcNow.AddMinutes(expirationMinutes),
                signingCredentials: credentials);

            return new JwtSecurityTokenHandler().WriteToken(token);
        }
        private async Task<Dictionary<string, string>> BuildPermissionsAsync(string staffType)
        {
            var result = new Dictionary<string, string>();

            if (staffType == StaffType.Manager.ToString())
            {
                foreach (var key in PermissionDomains.AllowedValues.Keys)
                    result[key] = "Allowed";
                return result;
            }

            var rows = await _context.StaffTypePermissions
                .AsNoTracking()
                .Where(p => p.StaffType == staffType)
                .ToDictionaryAsync(p => p.PermissionKey, p => p.Value);

            // الموديولات الجديدة اللي ما اتحفظتش بتورث من الموديول القديم اللي كان بيغطيها
            return PermissionDomains.Effective(rows);
        }
    }
}