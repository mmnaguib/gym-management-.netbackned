using gym.Data.Dtos;
using gym.Data.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
namespace gym.Data
{
    public class AppDbContext : IdentityDbContext<ApplicationUser>
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        public DbSet<Setting> Settings { get; set; }
        public DbSet<Plan> Plans { get; set; }
        public DbSet<Subscription> Subscriptions { get; set; }
        public DbSet<Trainee> Trainees { get; set; }
        public DbSet<Attendance> Attendance { get; set; }
        public DbSet<StaffProfile> Staffs { get; set; }
        
        public DbSet<Parent> Parents { get; set; }
        public DbSet<Payment> Payments { get; set; }
        public DbSet<StaffTypePermission> StaffTypePermissions { get; set; }
        public DbSet<AuditLog> AuditLogs { get; set; }
        public DbSet<PaymentRequest> PaymentRequests { get; set; }

        public DbSet<TrainingPlan> TrainingPlans => Set<TrainingPlan>();
        public DbSet<TrainingPlanDay> TrainingPlanDays => Set<TrainingPlanDay>();
        public DbSet<TrainingPlanExercise> TrainingPlanExercises => Set<TrainingPlanExercise>();
        public DbSet<NutritionPlan> NutritionPlans => Set<NutritionPlan>();
        public DbSet<NutritionMeal> NutritionMeals => Set<NutritionMeal>();
        public DbSet<BodyMeasurement> BodyMeasurements => Set<BodyMeasurement>();
        public DbSet<Exercise> Exercises => Set<Exercise>();
        public DbSet<TrainingPlanTemplate> TrainingPlanTemplates => Set<TrainingPlanTemplate>();
        public DbSet<TrainingPlanTemplateDay> TrainingPlanTemplateDays => Set<TrainingPlanTemplateDay>();
        public DbSet<TrainingPlanTemplateExercise> TrainingPlanTemplateExercises => Set<TrainingPlanTemplateExercise>();
        public DbSet<TraineeIntake> TraineeIntakes => Set<TraineeIntake>();
        public DbSet<CompletedExercise> CompletedExercises => Set<CompletedExercise>();
        public DbSet<Expense> Expenses => Set<Expense>();
        public DbSet<Conversation> Conversations => Set<Conversation>();
        public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
        public DbSet<Machine> Machines => Set<Machine>();
        public DbSet<EmployeeSalaryAdjustment> EmployeeSalaryAdjustments => Set<EmployeeSalaryAdjustment>();
        public DbSet<SalaryPayment> SalaryPayments => Set<SalaryPayment>();
        public DbSet<MachineMaintenanceLog> MachineMaintenanceLogs => Set<MachineMaintenanceLog>();
        public DbSet<GymScheduleSlot> GymScheduleSlots => Set<GymScheduleSlot>();

        public DbSet<Product> Products => Set<Product>();
        public DbSet<ProductSale> ProductSales => Set<ProductSale>();
        public DbSet<CashShift> CashShifts => Set<CashShift>();
        public DbSet<CashMovement> CashMovements => Set<CashMovement>();
        public DbSet<Refund> Refunds => Set<Refund>();
        public DbSet<RefundItem> RefundItems => Set<RefundItem>();
        public DbSet<SubscriptionFreeze> SubscriptionFreezes => Set<SubscriptionFreeze>();
        public DbSet<MemberFollowUp> MemberFollowUps => Set<MemberFollowUp>();
        public DbSet<PlanOffer> PlanOffers => Set<PlanOffer>();
        public DbSet<SubscriptionPlanChange> SubscriptionPlanChanges => Set<SubscriptionPlanChange>();
        public DbSet<Lead> Leads => Set<Lead>();
        public DbSet<LeadActivity> LeadActivities => Set<LeadActivity>();

        /// <summary>اتكتب سجل عمليات في الطلب ده؟ (عشان الفلتر العام ما يكررهوش)</summary>
        public bool AuditWritten { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Setting>()
                .HasIndex(s => s.Key)
                .IsUnique();
            modelBuilder.Entity<Plan>().Property(p => p.Price).HasPrecision(18, 2);
            modelBuilder.Entity<Subscription>().Property(s => s.Price).HasPrecision(18, 2);

            // التجميد والمتابعة
            modelBuilder.Entity<SubscriptionFreeze>(e =>
            {
                e.HasOne(f => f.Subscription).WithMany(s => s.Freezes)
                    .HasForeignKey(f => f.SubscriptionId).OnDelete(DeleteBehavior.Cascade);
                e.Property(f => f.Reason).HasMaxLength(300);
                e.HasIndex(f => new { f.SubscriptionId, f.StartDate });
            });
            modelBuilder.Entity<MemberFollowUp>(e =>
            {
                e.HasOne(f => f.Trainee).WithMany()
                    .HasForeignKey(f => f.TraineeId).OnDelete(DeleteBehavior.Cascade);
                e.Property(f => f.Reason).HasMaxLength(20);
                e.Property(f => f.Channel).HasMaxLength(20);
                e.Property(f => f.Note).HasMaxLength(500);
                e.HasIndex(f => new { f.TraineeId, f.Date });
            });
            modelBuilder.Entity<Trainee>().Property(t => t.PhotoUrl).HasMaxLength(300);

            modelBuilder.Entity<Trainee>()
                .HasIndex(t => t.CardNumber).IsUnique().HasFilter("[CardNumber] IS NOT NULL");

            modelBuilder.Entity<Trainee>()
                .HasOne(t => t.User).WithOne().HasForeignKey<Trainee>(t => t.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Trainee>()
                .HasOne(t => t.Parent).WithMany(p => p.Trainees).HasForeignKey(t => t.ParentId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Subscription>()
                .HasOne(s => s.Trainee).WithMany(t => t.Subscriptions).HasForeignKey(s => s.TraineeId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Subscription>()
                .HasOne(s => s.Plan).WithMany(p => p.Subscriptions).HasForeignKey(s => s.PlanId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Attendance>()
                .HasOne(a => a.Trainee).WithMany(t => t.Attendance).HasForeignKey(a => a.TraineeId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Attendance>()
                .HasOne(a => a.Subscription).WithMany(s => s.Attendance).HasForeignKey(a => a.SubscriptionId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Payment>()
                .HasOne(p => p.Subscription).WithMany(s => s.Payments).HasForeignKey(p => p.SubscriptionId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Payment>()
                .HasOne(p => p.Trainee).WithMany(t => t.Payments).HasForeignKey(p => p.TraineeId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Attendance>()
                .HasIndex(a => new { a.TraineeId, a.CheckInTime }).IsUnique();

            modelBuilder.Entity<StaffProfile>()
    .HasOne(s => s.User).WithOne().HasForeignKey<StaffProfile>(s => s.UserId)
    .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<StaffProfile>()
                .HasIndex(s => s.UserId).IsUnique();
            modelBuilder.Entity<Parent>()
    .HasOne(p => p.User).WithOne().HasForeignKey<Parent>(p => p.UserId)
    .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<TrainingPlan>()
    .HasIndex(p => p.TraineeId);
            modelBuilder.Entity<NutritionPlan>()
                .HasIndex(p => p.TraineeId);

            modelBuilder.Entity<Expense>().Property(e => e.Amount).HasPrecision(18, 2);
            modelBuilder.Entity<Expense>().Property(e => e.Category).HasMaxLength(100);
            modelBuilder.Entity<Expense>().HasIndex(e => e.Date);

            // المنتجات: دقة الفلوس + فهارس للتقارير
            modelBuilder.Entity<ProductSale>().Property(s => s.TotalAmount).HasPrecision(18, 2);
            modelBuilder.Entity<ProductSale>().Property(s => s.PaymentMethod).HasMaxLength(30).HasDefaultValue("Cash");
            modelBuilder.Entity<ProductSale>().HasIndex(s => s.Date);
            modelBuilder.Entity<ProductSaleItem>().Property(i => i.UnitPriceAtSale).HasPrecision(18, 2);
            modelBuilder.Entity<ProductSaleItem>().Property(i => i.UnitCostAtSale).HasPrecision(18, 2);
            modelBuilder.Entity<Payment>().HasIndex(p => p.Date);

            // ===== الورديات والمرتجعات =====
            modelBuilder.Entity<Payment>().Property(p => p.RefundedAmount).HasPrecision(18, 2);
            modelBuilder.Entity<Payment>()
                .HasOne(p => p.CashShift).WithMany().HasForeignKey(p => p.CashShiftId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ProductSale>()
                .HasOne(s => s.CashShift).WithMany().HasForeignKey(s => s.CashShiftId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<CashShift>(e =>
            {
                e.Ignore(x => x.IsOpen);
                e.Property(x => x.StaffUserId).HasMaxLength(450);
                e.Property(x => x.StaffName).HasMaxLength(200);
                e.Property(x => x.OpeningCash).HasPrecision(18, 2);
                e.Property(x => x.CountedCash).HasPrecision(18, 2);
                e.Property(x => x.ExpectedCash).HasPrecision(18, 2);
                e.Property(x => x.Difference).HasPrecision(18, 2);
                e.HasIndex(x => new { x.StaffUserId, x.ClosedAt });
                e.HasIndex(x => x.OpenedAt);
            });

            modelBuilder.Entity<CashMovement>(e =>
            {
                e.Property(x => x.Amount).HasPrecision(18, 2);
                e.Property(x => x.Type).HasMaxLength(10);
                e.HasOne(x => x.CashShift).WithMany(s => s.Movements)
                    .HasForeignKey(x => x.CashShiftId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Refund>(e =>
            {
                e.Property(x => x.Amount).HasPrecision(18, 2);
                e.Property(x => x.Type).HasMaxLength(20);
                e.Property(x => x.PaymentMethod).HasMaxLength(30);
                e.HasIndex(x => x.Date);
                e.HasOne(x => x.Payment).WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.ProductSale).WithMany().HasForeignKey(x => x.ProductSaleId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.CashShift).WithMany().HasForeignKey(x => x.CashShiftId).OnDelete(DeleteBehavior.Restrict);
            });

            // ===== مصروف من الدرج =====
            modelBuilder.Entity<Expense>().Property(e => e.PaymentMethod).HasMaxLength(30);
            modelBuilder.Entity<Expense>()
                .HasOne(e => e.CashShift).WithMany().HasForeignKey(e => e.CashShiftId)
                .OnDelete(DeleteBehavior.Restrict);

            // ===== العروض وتغيير الباقة =====
            modelBuilder.Entity<PlanOffer>(e =>
            {
                e.Property(x => x.Name).HasMaxLength(100);
                e.Property(x => x.DiscountType).HasMaxLength(10);
                e.Property(x => x.Value).HasPrecision(18, 2);
                e.Property(x => x.StaffName).HasMaxLength(200);
                e.HasOne(x => x.Plan).WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
                e.HasIndex(x => new { x.StartDate, x.EndDate });
            });
            modelBuilder.Entity<Subscription>().Property(s => s.DiscountAmount).HasPrecision(18, 2);
            modelBuilder.Entity<Subscription>()
                .HasOne(s => s.Offer).WithMany().HasForeignKey(s => s.OfferId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SubscriptionPlanChange>(e =>
            {
                e.Property(x => x.Type).HasMaxLength(20);
                e.Property(x => x.OldPrice).HasPrecision(18, 2);
                e.Property(x => x.NewPrice).HasPrecision(18, 2);
                e.Property(x => x.Notes).HasMaxLength(300);
                e.Property(x => x.StaffName).HasMaxLength(200);
                e.HasOne(x => x.Subscription).WithMany().HasForeignKey(x => x.SubscriptionId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            // ===== مدة الباقة =====
            modelBuilder.Entity<Plan>().Property(p => p.DurationUnit).HasMaxLength(10);

            // ===== العملاء المحتملين =====
            modelBuilder.Entity<Lead>(e =>
            {
                e.Property(x => x.Name).HasMaxLength(100);
                e.Property(x => x.Phone).HasMaxLength(20);
                e.Property(x => x.Source).HasMaxLength(20);
                e.Property(x => x.Status).HasMaxLength(20);
                e.Property(x => x.Notes).HasMaxLength(500);
                e.Property(x => x.LostReason).HasMaxLength(200);
                e.Property(x => x.StaffName).HasMaxLength(200);
                e.HasOne(x => x.InterestedPlan).WithMany().HasForeignKey(x => x.InterestedPlanId)
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasIndex(x => x.Phone);
                e.HasIndex(x => new { x.Status, x.NextFollowUp });
            });
            modelBuilder.Entity<LeadActivity>(e =>
            {
                e.Property(x => x.Type).HasMaxLength(20);
                e.Property(x => x.Note).HasMaxLength(500);
                e.Property(x => x.StaffName).HasMaxLength(200);
                e.HasOne(x => x.Lead).WithMany(l => l.Activities).HasForeignKey(x => x.LeadId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<RefundItem>(e =>
            {
                e.Property(x => x.UnitPrice).HasPrecision(18, 2);
                e.Property(x => x.UnitCost).HasPrecision(18, 2);
                e.HasOne(x => x.Refund).WithMany(r => r.Items).HasForeignKey(x => x.RefundId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            });
        }


    }
}

