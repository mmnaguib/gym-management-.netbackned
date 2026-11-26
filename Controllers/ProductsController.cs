using gym.Data;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = AppRoles.Staff)]
[RequireModule(PermissionModules.StaffPermissions)]
public class ProductsController : ControllerBase
{
    private readonly AppDbContext _context;
    public ProductsController(AppDbContext context) => _context = context;

    private string CurrentStaffName =>
        User.FindFirst("fullName")?.Value is { Length: > 0 } full ? full : User.Identity?.Name ?? "";

    private static string? Validate(Product dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name)) return "اكتب اسم المنتج";
        if (dto.PurchasePrice < 0 || dto.SalePrice < 0) return "الأسعار لازم تكون موجبة";
        if (dto.AvaliableQuantity < 0 || dto.MinStock < 0) return "الكمية لازم تكون موجبة";
        return null;
    }

    // العرض والبيع متاحين كمان لموظف الخزنة (صلاحية المدفوعات)، الإضافة والتعديل للإدارة بس
    [HttpGet]
    [RequireModule(PermissionModules.Payments, PermissionModules.StaffPermissions)]
    public async Task<IActionResult> GetAll() =>
        Ok(await _context.Products.OrderBy(p => p.Name).ToListAsync());

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] Product dto)
    {
        var error = Validate(dto);
        if (error != null) return BadRequest(new { message = error });

        dto.Id = 0;
        dto.Name = dto.Name.Trim();
        dto.StaffName = CurrentStaffName;
        _context.Add(dto);
        await _context.SaveChangesAsync();
        return Ok(new { message = "تم إضافة المنتج", product = dto });
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(int id, [FromBody] Product dto)
    {
        var product = await _context.Products.FindAsync(id);
        if (product == null) return NotFound();

        var error = Validate(dto);
        if (error != null) return BadRequest(new { message = error });

        product.Name = dto.Name.Trim();
        product.PurchasePrice = dto.PurchasePrice;
        product.SalePrice = dto.SalePrice;
        product.AvaliableQuantity = dto.AvaliableQuantity;
        product.MinStock = dto.MinStock;

        await _context.SaveChangesAsync();
        return Ok(new { message = "تم تعديل المنتج" });
    }

    public class SellItemDto
    {
        public int ProductId { get; set; }
        public int Quantity { get; set; }
    }
    public class SellDto
    {
        public List<SellItemDto> Items { get; set; } = new();
        public string? PaymentMethod { get; set; }
        public string? Notes { get; set; }
    }

    [HttpPost("sell")]
    [RequireModule(PermissionModules.Payments, PermissionModules.StaffPermissions)]
    public async Task<IActionResult> Sell([FromBody] SellDto dto)
    {
        if (dto.Items == null || dto.Items.Count == 0)
            return BadRequest(new { message = "اختر منتج واحد على الأقل" });

        var (shiftId, shiftError) = await ShiftQueries.ResolveForMoneyAsync(_context, User);
        if (shiftError != null) return shiftError;

        var method = string.IsNullOrWhiteSpace(dto.PaymentMethod) ? "Cash" : dto.PaymentMethod;
        if (!RevenueQueries.AllowedMethods.Contains(method))
            return BadRequest(new { message = "طريقة الدفع غير صحيحة" });

        // نفس المنتج مكرر في السلة → نجمعه في سطر واحد عشان فحص المخزون يبقى صح
        dto.Items = dto.Items
            .GroupBy(i => i.ProductId)
            .Select(g => new SellItemDto { ProductId = g.Key, Quantity = g.Sum(x => x.Quantity) })
            .ToList();

        var ids = dto.Items.Select(i => i.ProductId).ToList();
        var products = await _context.Products.Where(p => ids.Contains(p.Id)).ToListAsync();

        // المرحلة الأولى: تحقق كامل قبل أي تعديل
        foreach (var item in dto.Items)
        {
            var product = products.FirstOrDefault(p => p.Id == item.ProductId);
            if (product == null)
                return BadRequest(new { message = $"منتج غير موجود (Id: {item.ProductId})" });
            if (item.Quantity <= 0)
                return BadRequest(new { message = $"كمية غير صحيحة لـ {product.Name}" });
            if (product.AvaliableQuantity < item.Quantity)
                return BadRequest(new { message = $"الكمية المتاحة من {product.Name} أقل من المطلوب ({product.AvaliableQuantity} متاح)" });
        }

        // المرحلة الثانية: التنفيذ
        var sale = new ProductSale
        {
            Date = AppClock.Now,
            StaffName = CurrentStaffName,
            PaymentMethod = method,
            Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
            CashShiftId = shiftId,
        };
        decimal total = 0;

        foreach (var item in dto.Items)
        {
            var product = products.First(p => p.Id == item.ProductId);
            var lineTotal = product.SalePrice * item.Quantity;
            total += lineTotal;

            sale.Items.Add(new ProductSaleItem
            {
                ProductId = product.Id,
                Quantity = item.Quantity,
                UnitPriceAtSale = product.SalePrice,
                UnitCostAtSale = product.PurchasePrice,
            });

            product.AvaliableQuantity -= item.Quantity;
        }

        sale.TotalAmount = total;
        _context.Add(sale);
        await _context.SaveChangesAsync();

        return Ok(new { message = "تمت عملية البيع بنجاح", saleId = sale.Id, total = sale.TotalAmount });
    }

    [HttpGet("sales")]
    [RequireModule(PermissionModules.Payments, PermissionModules.StaffPermissions)]
    public async Task<IActionResult> GetSales([FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        var q = _context.ProductSales.Include(s => s.Items).ThenInclude(i => i.Product).AsQueryable();
        if (from.HasValue) q = q.Where(s => s.Date >= from.Value);
        if (to.HasValue) q = q.Where(s => s.Date <= to.Value);

        return Ok(await q.OrderByDescending(s => s.Date).Select(s => new
        {
            s.Id,
            s.Date,
            s.TotalAmount,
            s.StaffName,
            s.PaymentMethod,
            s.Notes,
            Items = s.Items.Select(i => new { i.Product.Name, i.Quantity, i.UnitPriceAtSale })
        }).ToListAsync());
    }
}