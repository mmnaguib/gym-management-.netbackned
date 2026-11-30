namespace gym.Eums
{
    public interface IWhatsAppService
    {
        /// <summary>رسالة ترحيب للعضو الجديد — true لو اتبعتت فعلًا (false لو الواتساب مش متضبط أو البوابة رفضت)</summary>
        Task<bool> SendWelcomeMessageAsync(
            string phoneNumber,
            string fullName,
            string cardNumber,
            bool isMinor,
            string? tempPassword = null,
            CancellationToken cancellationToken = default);

        /// <summary>رسالة نصية عامة (الرقم بصيغة دولية من غير + : 2010xxxxxxxx)</summary>
        Task<bool> SendAsync(string to, string body, CancellationToken cancellationToken = default);
    }
}
