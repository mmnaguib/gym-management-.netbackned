namespace gym.Data.Models
{
    public class Product
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public decimal PurchasePrice { get; set; }
        public decimal SalePrice { get; set; }
        public int AvaliableQuantity { get; set; }
        public string StaffName { get; set; } = string.Empty;
        public int MinStock { get; set; } = 0; // لتنبيه "قارب على النفاد"
    }

    public class ProductSale
    {
        public int Id { get; set; }
        public DateTime Date { get; set; }
        public decimal TotalAmount { get; set; }
        public string StaffName { get; set; } = string.Empty;
        // Cash / Visa / VodafoneCash / Transfer — عشان تقسيم الإيراد حسب طريقة الدفع يشمل المنتجات
        public string PaymentMethod { get; set; } = "Cash";
        public string? Notes { get; set; }
        public int? CashShiftId { get; set; }
        public CashShift? CashShift { get; set; }
        public List<ProductSaleItem> Items { get; set; } = new();
    }

    public class ProductSaleItem
    {
        public int Id { get; set; }
        public int ProductSaleId { get; set; }
        public ProductSale ProductSale { get; set; }
        public int ProductId { get; set; }
        public Product Product { get; set; }
        public int Quantity { get; set; }
        public decimal UnitPriceAtSale { get; set; } // السعر وقت البيع، مش السعر الحالي للمنتج
        public decimal UnitCostAtSale { get; set; }  // سعر الشراء وقت البيع — لحساب ربح المنتجات بدقة
        public int RefundedQuantity { get; set; }    // الكمية اللي رجعت (عشان ما يترجعش أكتر من المباع)
    }
}
