using gym.Data.Models;

namespace gym.Data
{
    public static class AuditLogger
    {
        public static async Task Log(AppDbContext ctx, string staffName, string action, string? details = null)
        {
            ctx.AuditWritten = true; // الفلتر العام ما يكررش السجل
            ctx.AuditLogs.Add(new AuditLog { StaffName = staffName, Action = action, Details = details, Time = AppClock.Now });
            await ctx.SaveChangesAsync();
        }
    }
}
