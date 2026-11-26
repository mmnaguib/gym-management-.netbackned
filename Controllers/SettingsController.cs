using gym.Data;
using gym.Data.Dtos;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace gym.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = AppRoles.Staff)]
    [RequireModule(PermissionModules.Settings)]
    public class SettingsController : ControllerBase
    {
        protected readonly AppDbContext _context;
        public SettingsController(AppDbContext context)
        {
            _context = context;
        }
        // اسم الجيم واللوجو واللون بيظهروا في صفحة الدخول والـ Sidebar لكل المستخدمين
        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> GetSettings()
        {
            var settings = await _context.Settings.ToDictionaryAsync(x => x.Key, x => x.Value);
            return Ok(settings);
        }

        [HttpPut]
        public async Task<IActionResult> UpdateSettings(
    [FromBody] UpdateSettingsDto data)
        {
            var settingsData = new Dictionary<string, string>
    {
        { SettingKeys.GymName, data.GymName },
        { SettingKeys.GymAddress, data.GymAddress },
        { SettingKeys.GymPhone, data.GymPhone },
        {
            SettingKeys.SubscriptionReminderDays,
            data.SubscriptionReminderDays.ToString()
        },
        { SettingKeys.PrimaryColor, data.PrimaryColor },
        { SettingKeys.GymAbout, data.GymAbout?.Trim() ?? "" },
        { SettingKeys.WorkingHours, data.WorkingHours?.Trim() ?? "" },
        { SettingKeys.WhatsAppNumber, data.WhatsAppNumber?.Trim() ?? "" },
        { SettingKeys.FacebookUrl, data.FacebookUrl?.Trim() ?? "" },
        { SettingKeys.InstagramUrl, data.InstagramUrl?.Trim() ?? "" }
    };

            var keys = settingsData.Keys.ToList();

            var existingSettings = await _context.Settings
                .Where(x => keys.Contains(x.Key))
                .ToListAsync();

            foreach (var item in settingsData)
            {
                var setting = existingSettings
                    .FirstOrDefault(x => x.Key == item.Key);

                if (setting == null)
                {
                    _context.Settings.Add(new Setting
                    {
                        Key = item.Key,
                        Value = item.Value
                    });
                }
                else
                {
                    setting.Value = item.Value;
                }
            }

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "تم حفظ الاعدادات بنجاح"
            });
        }
        [HttpPost("upload-logo")]
        public async Task<IActionResult> UploadLogo(IFormFile file)
        {
            if (file == null || file.Length == 0)
                return BadRequest("Please select an image");

            // Validate image extension
            var allowedExtensions = new[] { ".jpg", ".jpeg", ".png" };

            var extension = Path.GetExtension(file.FileName).ToLower();

            if (!allowedExtensions.Contains(extension))
                return BadRequest("Invalid image format");

            // Create uploads directory
            var uploadsFolder = Path.Combine(
                Directory.GetCurrentDirectory(),
                "wwwroot",
                "uploads"
            );

            if (!Directory.Exists(uploadsFolder))
                Directory.CreateDirectory(uploadsFolder);

            // Generate unique file name
            var fileName = $"{Guid.NewGuid()}{extension}";

            var filePath = Path.Combine(uploadsFolder, fileName);

            // Save image
            using (var stream = new FileStream(filePath, FileMode.Create))
            {
                await file.CopyToAsync(stream);
            }

            // Save image path in database
            var imageUrl = $"/uploads/{fileName}";

            var setting = await _context.Settings
                .FirstOrDefaultAsync(x => x.Key == SettingKeys.GymLogo);

            if (setting == null)
            {
                setting = new Setting
                {
                    Key = SettingKeys.GymLogo,
                    Value = imageUrl
                };

                _context.Settings.Add(setting);
            }
            else
            {
                setting.Value = imageUrl;
            }

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Logo uploaded successfully",
                logoUrl = imageUrl
            });
        }
    }
}
