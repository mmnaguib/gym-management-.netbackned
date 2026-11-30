using gym.Data;
using gym.Eums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Text.Json;

/// <summary>
/// إعدادات بوابة الواتساب (قسم "WhatsApp" في appsettings).
/// التوكن الحقيقي يتحط في appsettings.Development.local.json / appsettings.Production.json — مش في appsettings.json.
/// </summary>
public class WhatsAppOptions
{
    // UltraMsg (الافتراضي) أو Generic (بوابة بتاخد JSON: { to, message } على BaseUrl)
    public string Provider { get; set; } = "UltraMsg";
    public string BaseUrl { get; set; } = "https://api.ultramsg.com";
    public string InstanceId { get; set; } = string.Empty;
    public string ApiToken { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;

    /// <summary>متضبط فعلًا؟ (مش فاضي ومش القيم المثال)</summary>
    public bool IsConfigured =>
        Enabled
        && !string.IsNullOrWhiteSpace(BaseUrl)
        && !string.IsNullOrWhiteSpace(ApiToken) && ApiToken != "your-api-token"
        && (!IsUltraMsg || (!string.IsNullOrWhiteSpace(InstanceId) && InstanceId != "instance12345"));

    public bool IsUltraMsg =>
        Provider.Equals("UltraMsg", StringComparison.OrdinalIgnoreCase)
        || BaseUrl.Contains("ultramsg", StringComparison.OrdinalIgnoreCase);
}

public class WhatsAppService : IWhatsAppService
{
    private readonly HttpClient _httpClient;
    private readonly AppDbContext _context;
    private readonly WhatsAppOptions _options;
    private readonly ILogger<WhatsAppService> _logger;

    public WhatsAppService(
        HttpClient httpClient,
        AppDbContext context,
        IOptions<WhatsAppOptions> options,
        ILogger<WhatsAppService> logger)
    {
        _httpClient = httpClient;
        _context = context;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<bool> SendWelcomeMessageAsync(
        string phoneNumber,
        string fullName,
        string cardNumber,
        bool isMinor,
        string? tempPassword = null,
        CancellationToken cancellationToken = default)
    {
        if (!_options.IsConfigured)
        {
            _logger.LogInformation("WhatsApp غير متضبط — رسالة الترحيب ما اتبعتتش");
            return false;
        }

        var to = NormalizeEgyptPhone(phoneNumber);
        if (to == null)
        {
            _logger.LogWarning("رقم غير صالح للواتساب: {Phone}", phoneNumber);
            return false;
        }

        var gymName = await _context.Settings.AsNoTracking()
            .Where(s => s.Key == SettingKeys.GymName)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken);

        // الكارت والباسورد بأرقام إنجليزي عشان تتكتب صح في شاشة الدخول
        var loginInfo = isMinor || string.IsNullOrEmpty(tempPassword)
            ? "تسجيل الحضور بالكارت أو كود الـ QR."
            : $"بيانات الدخول للتطبيق:\nاسم المستخدم: {cardNumber}\nكلمة المرور المؤقتة: {tempPassword}\n(هيُطلب منك تغييرها أول مرة تدخل)";

        var body =
            $"أهلًا {fullName} 👋\n" +
            $"تم تسجيلك بنجاح في {(string.IsNullOrWhiteSpace(gymName) ? "الجيم" : gymName)} 💪\n" +
            $"رقم الكارت: {cardNumber}\n" +
            loginInfo;

        return await SendAsync(to, body, cancellationToken);
    }

    /// <summary>إرسال رسالة نصية — true لو البوابة أكدت الإرسال</summary>
    public async Task<bool> SendAsync(string to, string body, CancellationToken cancellationToken = default)
    {
        using var request = _options.IsUltraMsg ? UltraMsgRequest(to, body) : GenericRequest(to, body);
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("WhatsApp gateway HTTP {Status}: {Body}", (int)response.StatusCode, Trim(text));
            return false;
        }

        // UltraMsg بيرجّع 200 حتى لو فيه خطأ: {"error": "..."} — والنجاح {"sent":"true", ...}
        if (_options.IsUltraMsg)
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                if (root.TryGetProperty("error", out var err))
                {
                    _logger.LogWarning("UltraMsg error: {Error}", Trim(err.ToString()));
                    return false;
                }
                if (root.TryGetProperty("sent", out var sent) && sent.ToString() != "true")
                {
                    _logger.LogWarning("UltraMsg not sent: {Body}", Trim(text));
                    return false;
                }
            }
            catch (JsonException)
            {
                _logger.LogWarning("UltraMsg response غير مفهوم: {Body}", Trim(text));
                return false;
            }
        }
        return true;
    }

    // UltraMsg: POST {BaseUrl}/{instance}/messages/chat  (form: token, to, body)
    private HttpRequestMessage UltraMsgRequest(string to, string body)
    {
        var url = $"{_options.BaseUrl.TrimEnd('/')}/{_options.InstanceId.Trim()}/messages/chat";
        return new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["token"] = _options.ApiToken,
                ["to"] = "+" + to,
                ["body"] = body,
            })
        };
    }

    // بوابة عامة: POST {BaseUrl} JSON { to, message } + هيدر X-Api-Key
    private HttpRequestMessage GenericRequest(string to, string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, _options.BaseUrl)
        {
            Content = JsonContent.Create(new { to, message = body })
        };
        request.Headers.Add("X-Api-Key", _options.ApiToken);
        return request;
    }

    /// <summary>01012345678 / 1012345678 / +201012345678 / ٠١٠... → 201012345678 (null لو مش رقم موبايل صالح)</summary>
    public static string? NormalizeEgyptPhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        var digits = new string(phone
            .Select(c => c >= '٠' && c <= '٩' ? (char)('0' + c - '٠')
                : c >= '۰' && c <= '۹' ? (char)('0' + c - '۰') : c)
            .Where(c => c >= '0' && c <= '9')
            .ToArray());

        if (digits.StartsWith("0020")) digits = digits[2..];
        if (digits.Length == 11 && digits.StartsWith("01")) digits = "2" + digits;
        else if (digits.Length == 10 && digits.StartsWith("1")) digits = "20" + digits;

        return digits.Length >= 11 && digits.Length <= 15 ? digits : null;
    }

    private static string Trim(string s) => s.Length > 300 ? s[..300] : s;
}
