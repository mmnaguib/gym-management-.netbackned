using System.Security.Claims;

namespace gym.Data
{
    public static class UserExtensions
    {
        /// <summary>
        /// اسم الموظف الموحّد في كل السيستم (السجل، الدفعات، الورديات، المصروفات ...):
        /// الاسم الكامل من البروفايل (claim "fullName")، ولو مش موجود اسم المستخدم.
        /// قبل كده بعض الشاشات كانت بتسجل اسم المستخدم (رقم التليفون) وبعضها الاسم الكامل.
        /// </summary>
        public static string StaffName(this ClaimsPrincipal user)
        {
            var full = user.FindFirst("fullName")?.Value;
            if (!string.IsNullOrWhiteSpace(full)) return full.Trim();
            return user.FindFirst("name")?.Value ?? user.Identity?.Name ?? "";
        }
    }
}
