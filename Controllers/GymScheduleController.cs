using gym.Data;
using gym.Data.Dtos;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = AppRoles.Staff)]
public class GymScheduleController : ControllerBase
{
    private readonly AppDbContext _context;
    public GymScheduleController(AppDbContext context) => _context = context;

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var slots = await _context.GymScheduleSlots
            .OrderBy(s => s.DayOfWeek).ThenBy(s => s.Gender).ThenBy(s => s.StartTime)
            .ToListAsync();
        return Ok(slots);
    }

    // بيحوّل أي فترة (حتى لو عدّت نص الليل) لـ interval أو اتنين بالدقايق من 0 لـ 1440
    private static List<(int start, int end)> ToIntervals(TimeSpan start, TimeSpan end)
    {
        int s = (int)start.TotalMinutes;
        int e = (int)end.TotalMinutes;
        if (e > s) return new() { (s, e) };
        return new() { (s, 1440), (0, e) }; // عدّت نص الليل
    }

    private static bool Overlaps(List<(int start, int end)> a, List<(int start, int end)> b)
    {
        foreach (var x in a)
            foreach (var y in b)
                if (x.start < y.end && y.start < x.end) return true;
        return false;
    }

    [HttpPost]
    public async Task<IActionResult> Add([FromBody] GymScheduleSlotDto dto)
    {
        if (dto.EndTime == dto.StartTime)
            return BadRequest(new { message = "وقت البداية والنهاية لازم يكونوا مختلفين" });

        var newIntervals = ToIntervals(dto.StartTime, dto.EndTime);

        var sameDayGender = await _context.GymScheduleSlots
            .Where(s => s.Gender == dto.Gender && s.DayOfWeek == dto.DayOfWeek)
            .ToListAsync();

        foreach (var ex in sameDayGender)
        {
            if (Overlaps(newIntervals, ToIntervals(ex.StartTime, ex.EndTime)))
                return BadRequest(new { message = "فيه موعد متداخل بالفعل لنفس اليوم ونفس الفئة" });
        }

        var slot = new GymScheduleSlot
        {
            DayOfWeek = dto.DayOfWeek,
            Gender = dto.Gender,
            StartTime = dto.StartTime,
            EndTime = dto.EndTime,
        };
        _context.Add(slot);
        await _context.SaveChangesAsync();
        return Ok(slot);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(int id)
    {
        var slot = await _context.GymScheduleSlots.FindAsync(id);
        if (slot == null) return NotFound();
        _context.Remove(slot);
        await _context.SaveChangesAsync();
        return Ok(new { message = "تم الحذف" });
    }
}