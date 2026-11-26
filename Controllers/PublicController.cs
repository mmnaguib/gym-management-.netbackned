using gym.Data;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace gym.Controllers
{
    // بيانات الصفحة العامة للجيم (من غير تسجيل دخول): الباقات والكباتن وبيانات التواصل
    [Route("api/[controller]")]
    [ApiController]
    [AllowAnonymous]
    public class PublicController : ControllerBase
    {
        private readonly AppDbContext _context;
        public PublicController(AppDbContext context) => _context = context;

        [HttpGet("gym")]
        public async Task<IActionResult> GetGym()
        {
            var s = await _context.Settings.ToDictionaryAsync(x => x.Key, x => x.Value);
            string? Get(string key) => s.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;

            var plans = await _context.Plans
                .Where(p => p.IsActive)
                .OrderBy(p => p.Price)
                .Select(p => new { p.Id, p.Name, p.Price, p.DurationInMonths, p.Description, p.SessionsPerWeek, p.TotalSessions })
                .ToListAsync();

            var captains = await _context.Staffs
                .Where(c => c.Type == StaffType.Captain && c.IsActive)
                .Select(c => new { c.Id, c.FirstName, c.LastName, c.Bio })
                .ToListAsync();

            return Ok(new
            {
                GymName = Get(SettingKeys.GymName),
                GymAddress = Get(SettingKeys.GymAddress),
                GymPhone = Get(SettingKeys.GymPhone),
                LogoUrl = Get(SettingKeys.GymLogo),
                PrimaryColor = Get(SettingKeys.PrimaryColor),
                About = Get(SettingKeys.GymAbout),
                WorkingHours = Get(SettingKeys.WorkingHours),
                WhatsAppNumber = Get(SettingKeys.WhatsAppNumber) ?? Get(SettingKeys.GymPhone),
                FacebookUrl = Get(SettingKeys.FacebookUrl),
                InstagramUrl = Get(SettingKeys.InstagramUrl),
                Plans = plans,
                Captains = captains
            });
        }
    }
}
