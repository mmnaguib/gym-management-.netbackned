namespace gym.Data.Models
{
    /// <summary>
    /// وردية خزنة (درج الكاش). الموظف بيفتحها لما يستلم الدرج ويقفلها لما يسلّمه.
    /// مش مربوطة بمواعيد شغل ثابتة: بتبدأ وتخلص بإيد الموظف.
    /// كل دفعة/بيعة/مرتجع بيسجلها الموظف وهو فاتح وردية بتتربط بيها تلقائي.
    /// </summary>
    public class CashShift
    {
        public int Id { get; set; }

        public string StaffUserId { get; set; } = string.Empty; // Identity user id (sub)
        public string StaffName { get; set; } = string.Empty;

        public DateTime OpenedAt { get; set; }
        public decimal OpeningCash { get; set; }          // الكاش اللي لقاه في الدرج أول الوردية
        public string? OpenNotes { get; set; }

        public DateTime? ClosedAt { get; set; }
        public string? ClosedByName { get; set; }          // ممكن المدير يقفلها بدل الموظف
        public decimal? CountedCash { get; set; }          // اللي الموظف عدّه فعلًا آخر الوردية
        public decimal? ExpectedCash { get; set; }         // اللي المفروض يكون موجود (snapshot وقت القفل)
        public decimal? Difference { get; set; }           // Counted - Expected  (سالب = عجز، موجب = زيادة)
        public string? CloseNotes { get; set; }

        public bool IsOpen => ClosedAt == null;

        public List<CashMovement> Movements { get; set; } = new();
    }

    /// <summary>
    /// حركة كاش يدوية جوه الوردية مش إيراد: سحب لمصروف نثري، تسليم فلوس للإدارة، فكة...
    /// </summary>
    public class CashMovement
    {
        public int Id { get; set; }
        public int CashShiftId { get; set; }
        public CashShift CashShift { get; set; } = null!;
        public string Type { get; set; } = CashMovementTypes.Out;   // In / Out
        public decimal Amount { get; set; }
        public string Reason { get; set; } = string.Empty;
        public DateTime Date { get; set; }
        public string StaffName { get; set; } = string.Empty;
    }

    public static class CashMovementTypes
    {
        public const string In = "In";
        public const string Out = "Out";
    }

    /// <summary>
    /// مرتجع: فلوس رجعت للعميل. يا إما على دفعة اشتراك، يا إما على بيعة منتجات.
    /// بيتخصم من الإيراد في تاريخه، وبيتربط بوردية اللي سجّله.
    /// </summary>
    public class Refund
    {
        public int Id { get; set; }
        public string Type { get; set; } = RefundTypes.Payment;     // Payment / ProductSale

        public int? PaymentId { get; set; }
        public Payment? Payment { get; set; }

        public int? ProductSaleId { get; set; }
        public ProductSale? ProductSale { get; set; }

        public decimal Amount { get; set; }
        public string PaymentMethod { get; set; } = "Cash";          // الفلوس رجعت إزاي
        public string Reason { get; set; } = string.Empty;
        public bool CancelledSubscription { get; set; }               // لو المرتجع كان إلغاء للاشتراك

        public DateTime Date { get; set; }
        public string StaffName { get; set; } = string.Empty;
        public int? CashShiftId { get; set; }
        public CashShift? CashShift { get; set; }

        public List<RefundItem> Items { get; set; } = new();
    }

    public static class RefundTypes
    {
        public const string Payment = "Payment";
        public const string ProductSale = "ProductSale";
    }

    /// <summary>المنتجات اللي رجعت في مرتجع بيعة (وبترجع للمخزون).</summary>
    public class RefundItem
    {
        public int Id { get; set; }
        public int RefundId { get; set; }
        public Refund Refund { get; set; } = null!;
        public int ProductSaleItemId { get; set; }
        public int ProductId { get; set; }
        public Product Product { get; set; } = null!;
        public int Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal UnitCost { get; set; }
        public bool Restocked { get; set; }
    }
}
