using gym.Data;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.IdentityModel.Tokens.Jwt;

namespace gym.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class ChatController : ControllerBase
    {
        private const int MaxBodyLength = 2000;

        private readonly AppDbContext _context;
        public ChatController(AppDbContext context) => _context = context;

        // ===================== Helpers =====================

        private int? ProfileId()
        {
            var raw = User.FindFirst("profileId")?.Value;
            return int.TryParse(raw, out var id) ? id : (int?)null;
        }

        private string Role() => User.FindFirst("role")?.Value ?? "";

        // الأدوار في التوكن "Staff" / "Trainee" / "Parent" — المقارنة من غير حساسية لحالة الحروف
        private bool IsRole(string role) => string.Equals(Role(), role, StringComparison.OrdinalIgnoreCase);
        private bool IsStaff => IsRole(AppRoles.Staff);
        private bool IsTrainee => IsRole(AppRoles.Trainee);
        private bool IsParent => IsRole(AppRoles.Parent);

        private string CurrentUserId() => User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? "";

        private string CurrentName()
        {
            var full = User.FindFirst("fullName")?.Value;
            return string.IsNullOrWhiteSpace(full) ? (User.FindFirst("name")?.Value ?? "") : full;
        }

        private bool IsParticipant(Conversation c)
        {
            var profileId = ProfileId();
            if (profileId == null) return false;

            if (c.Type == ConversationType.CaptainTrainee)
                return (IsStaff && c.CaptainId == profileId) || (IsTrainee && c.TraineeId == profileId);

            // ParentGym: أي موظف يقدر يرد (Inbox مشترك)، وولي الأمر صاحب المحادثة بس
            return IsStaff || (IsParent && c.ParentId == profileId);
        }

        private IQueryable<Conversation> MyConversations()
        {
            var profileId = ProfileId();
            var q = _context.Conversations.AsQueryable();

            if (IsStaff)
                return q.Where(c => (c.Type == ConversationType.CaptainTrainee && c.CaptainId == profileId)
                                 || c.Type == ConversationType.ParentGym);
            if (IsTrainee)
                return q.Where(c => c.Type == ConversationType.CaptainTrainee && c.TraineeId == profileId);
            if (IsParent)
                return q.Where(c => c.Type == ConversationType.ParentGym && c.ParentId == profileId);

            return q.Where(_ => false);
        }

        private static object ToDto(ChatMessage m, string myUserId) => new
        {
            m.Id,
            m.SenderRole,
            m.SenderName,
            m.Body,
            m.SentAt,
            IsMine = m.SenderUserId == myUserId,
            IsRead = m.ReadByRecipient
        };

        // ===================== Conversations =====================

        // GET api/Chat/conversations?type=CaptainTrainee|ParentGym
        [HttpGet("conversations")]
        [SkipModuleCheck]
        public async Task<IActionResult> GetConversations([FromQuery] ConversationType? type = null)
        {
            if (ProfileId() == null) return Forbid();
            var myUserId = CurrentUserId();

            var q = MyConversations();
            if (type != null) q = q.Where(c => c.Type == type);

            // قيم محلية عشان EF يترجمها كـ parameters
            var viewerIsTrainee = IsTrainee;
            var viewerIsParent = IsParent;

            var list = await q
                .OrderByDescending(c => c.LastMessageAt)
                .Select(c => new
                {
                    c.Id,
                    Type = c.Type.ToString(),
                    c.TraineeId,
                    c.ParentId,
                    c.CaptainId,
                    c.LastMessageAt,
                    OtherName = c.Type == ConversationType.CaptainTrainee
                        ? (viewerIsTrainee
                            ? (c.Captain != null ? c.Captain.FirstName + " " + c.Captain.LastName : "الكابتن")
                            : (c.Trainee != null ? c.Trainee.FirstName + " " + c.Trainee.LastName : ""))
                        : (viewerIsParent ? "إدارة الجيم" : (c.Parent != null ? c.Parent.FullName : "")),
                    LastMessage = c.Messages
                        .OrderByDescending(m => m.SentAt)
                        .Select(m => new { m.Body, IsMine = m.SenderUserId == myUserId })
                        .FirstOrDefault(),
                    UnreadCount = c.Messages.Count(m => !m.ReadByRecipient && m.SenderUserId != myUserId)
                })
                .ToListAsync();

            return Ok(list);
        }

        // GET api/Chat/unread-count — للبادج في الهيدر/الزرار العائم
        [HttpGet("unread-count")]
        [SkipModuleCheck]
        public async Task<IActionResult> GetUnreadCount()
        {
            if (ProfileId() == null) return Forbid();
            var myUserId = CurrentUserId();

            var count = await MyConversations()
                .SelectMany(c => c.Messages)
                .CountAsync(m => !m.ReadByRecipient && m.SenderUserId != myUserId);

            return Ok(new { count });
        }

        // ===================== Messages =====================

        // GET api/Chat/conversations/{id}/messages?afterId=123
        // afterId: يرجّع الرسائل الجديدة بس (للتحديث الدوري)
        [HttpGet("conversations/{id:int}/messages")]
        [SkipModuleCheck]
        public async Task<IActionResult> GetMessages(int id, [FromQuery] int? afterId = null)
        {
            var conversation = await _context.Conversations.FindAsync(id);
            if (conversation == null) return NotFound();
            if (!IsParticipant(conversation)) return Forbid();

            var myUserId = CurrentUserId();

            // علّم رسائل الطرف التاني كمقروءة
            var unread = await _context.ChatMessages
                .Where(m => m.ConversationId == id && m.SenderUserId != myUserId && !m.ReadByRecipient)
                .ToListAsync();
            foreach (var m in unread) m.ReadByRecipient = true;
            if (unread.Count > 0) await _context.SaveChangesAsync();

            var q = _context.ChatMessages.AsNoTracking().Where(m => m.ConversationId == id);
            if (afterId != null) q = q.Where(m => m.Id > afterId);

            var messages = await q
                .OrderBy(m => m.SentAt).ThenBy(m => m.Id)
                .Select(m => new
                {
                    m.Id,
                    m.SenderRole,
                    m.SenderName,
                    m.Body,
                    m.SentAt,
                    IsMine = m.SenderUserId == myUserId,
                    IsRead = m.ReadByRecipient
                })
                .ToListAsync();

            // حالة "اتقرت" لرسايلي القديمة (عشان علامة ✓✓ تتحدث من غير ما نرجّع كل الرسائل)
            var lastReadMineId = await _context.ChatMessages.AsNoTracking()
                .Where(m => m.ConversationId == id && m.SenderUserId == myUserId && m.ReadByRecipient)
                .OrderByDescending(m => m.Id)
                .Select(m => (int?)m.Id)
                .FirstOrDefaultAsync();

            return Ok(new { messages, lastReadMineId });
        }

        public class SendMessageDto { public string Body { get; set; } = ""; }

        // POST api/Chat/conversations/{id}/messages
        [HttpPost("conversations/{id:int}/messages")]
        [SkipModuleCheck]
        public async Task<IActionResult> SendMessage(int id, [FromBody] SendMessageDto dto)
        {
            var body = dto?.Body?.Trim() ?? "";
            if (body.Length == 0) return BadRequest(new { message = "اكتب رسالة" });
            if (body.Length > MaxBodyLength)
                return BadRequest(new { message = $"الرسالة طويلة، الحد الأقصى {MaxBodyLength} حرف" });

            var conversation = await _context.Conversations.FindAsync(id);
            if (conversation == null) return NotFound();
            if (!IsParticipant(conversation)) return Forbid();

            var message = new ChatMessage
            {
                ConversationId = id,
                SenderUserId = CurrentUserId(),
                SenderRole = Role(),
                SenderName = CurrentName(),
                Body = body,
                SentAt = DateTime.UtcNow,
            };
            _context.ChatMessages.Add(message);
            conversation.LastMessageAt = message.SentAt;
            await _context.SaveChangesAsync();

            return Ok(ToDto(message, message.SenderUserId));
        }

        // ===================== Open / start a conversation =====================

        // المتدرب بيفتح/يبدأ شات مع الكابتن بتاعه
        [HttpPost("conversations/with-captain")]
        [Authorize(Roles = AppRoles.Trainee)]
        [SkipModuleCheck]
        public async Task<IActionResult> GetOrCreateWithCaptain()
        {
            var traineeId = ProfileId();
            if (traineeId == null) return Forbid();

            var trainee = await _context.Trainees.AsNoTracking().FirstOrDefaultAsync(t => t.Id == traineeId);
            if (trainee?.CaptainId == null) return BadRequest(new { message = "لسه مش مشترك مع كابتن" });

            var captain = await _context.Staffs.AsNoTracking().FirstOrDefaultAsync(s => s.Id == trainee.CaptainId);

            var conv = await _context.Conversations.FirstOrDefaultAsync(c =>
                c.Type == ConversationType.CaptainTrainee && c.TraineeId == traineeId && c.CaptainId == trainee.CaptainId);

            if (conv == null)
            {
                conv = new Conversation { Type = ConversationType.CaptainTrainee, TraineeId = traineeId, CaptainId = trainee.CaptainId };
                _context.Conversations.Add(conv);
                await _context.SaveChangesAsync();
            }

            return Ok(new { conv.Id, OtherName = captain?.FullName ?? "الكابتن" });
        }

        // الكابتن بيفتح/يبدأ شات مع متدرب تابع له
        [HttpPost("conversations/with-trainee/{traineeId:int}")]
        [Authorize(Roles = AppRoles.Staff)]
        [SkipModuleCheck]
        public async Task<IActionResult> GetOrCreateWithTrainee(int traineeId)
        {
            var captainId = ProfileId();
            if (captainId == null) return Forbid();

            var trainee = await _context.Trainees.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == traineeId && t.CaptainId == captainId);
            if (trainee == null) return Forbid();

            var conv = await _context.Conversations.FirstOrDefaultAsync(c =>
                c.Type == ConversationType.CaptainTrainee && c.TraineeId == traineeId && c.CaptainId == captainId);

            if (conv == null)
            {
                conv = new Conversation { Type = ConversationType.CaptainTrainee, TraineeId = traineeId, CaptainId = captainId };
                _context.Conversations.Add(conv);
                await _context.SaveChangesAsync();
            }

            return Ok(new { conv.Id, OtherName = $"{trainee.FirstName} {trainee.LastName}" });
        }

        // ولي الأمر بيفتح/يبدأ شات مع الإدارة
        [HttpPost("conversations/with-gym")]
        [Authorize(Roles = AppRoles.Parent)]
        [SkipModuleCheck]
        public async Task<IActionResult> GetOrCreateWithGym()
        {
            var parentId = ProfileId();
            if (parentId == null) return Forbid();

            var conv = await _context.Conversations.FirstOrDefaultAsync(c =>
                c.Type == ConversationType.ParentGym && c.ParentId == parentId);

            if (conv == null)
            {
                conv = new Conversation { Type = ConversationType.ParentGym, ParentId = parentId };
                _context.Conversations.Add(conv);
                await _context.SaveChangesAsync();
            }

            return Ok(new { conv.Id, OtherName = "إدارة الجيم" });
        }
    }
}
