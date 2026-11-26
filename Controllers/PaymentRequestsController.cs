using gym.Data;
using gym.Data.Dtos;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace gym.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class PaymentRequestsController : ControllerBase
    {
        private static readonly string[] AllowedMethods = { "Cash", "Visa", "VodafoneCash", "Transfer" };
        protected readonly AppDbContext _context; private string? CurrentUserId =>

            User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub);

        public PaymentRequestsController(AppDbContext context)
        {
            _context = context;
        }

        [HttpPost("children/{childId}/payment-requests")]
        [Authorize(Roles = AppRoles.Parent)]
        public async Task<IActionResult> CreatePaymentRequest(int childId, CreatePaymentRequestDto dto)
        {
            var currentUserId = CurrentUserId;
            if (string.IsNullOrEmpty(currentUserId))
                return Unauthorized(new { message = "تعذر التحقق من هوية المستخدم" });

            var belongsToParent = await _context.Trainees
                .AnyAsync(t => t.Id == childId && t.Parent != null && t.Parent.UserId == currentUserId);
            if (!belongsToParent) return Forbid();

            if (!AllowedMethods.Contains(dto.PaymentMethod))
                return BadRequest(new { message = "طريقة دفع غير صحيحة" });

            var subscription = await _context.Subscriptions.FindAsync(dto.SubscriptionId);
            if (subscription == null || subscription.TraineeId != childId)
                return NotFound(new { message = "الاشتراك غير موجود" });

            var paidBefore = await _context.Payments
                .Where(p => p.SubscriptionId == subscription.Id)
                .SumAsync(p => (decimal?)(p.Amount - p.RefundedAmount)) ?? 0;
            var remaining = subscription.Price - paidBefore;

            if (dto.Amount > remaining)
                return BadRequest(new { message = $"المبلغ أكبر من المتبقي ({remaining})" });

            var request = new PaymentRequest
            {
                TraineeId = childId,
                SubscriptionId = subscription.Id,
                Amount = dto.Amount,
                PaymentMethod = dto.PaymentMethod,
                Notes = dto.Notes,
            };
            _context.PaymentRequests.Add(request);
            await _context.SaveChangesAsync();

            return Ok(new { request.Id, message = "تم إرسال طلب السداد، سيتم مراجعته من إدارة الجيم" });
        }

        [HttpGet("children/{childId}/payment-requests")]
        [Authorize(Roles = AppRoles.Parent)]
        public async Task<IActionResult> GetPaymentRequests(int childId)
        {
            var currentUserId = CurrentUserId;
            var belongsToParent = await _context.Trainees
                .AnyAsync(t => t.Id == childId && t.Parent != null && t.Parent.UserId == currentUserId);
            if (!belongsToParent) return Forbid();

            return Ok(await _context.PaymentRequests
                .Where(r => r.TraineeId == childId)
                .OrderByDescending(r => r.CreatedAt)
                .Take(10)
                .Select(r => new { r.Id, r.Amount, r.PaymentMethod, Status = r.Status.ToString(), r.CreatedAt })
                .ToListAsync());
        }
    }
}
