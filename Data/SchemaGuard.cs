using Microsoft.EntityFrameworkCore;

namespace gym.Data
{
    /// <summary>
    /// ضمان إن جداول وأعمدة آخر تحديثات موجودة حتى لو الـ migration ما اتطبقتش
    /// (مثلاً لو Migrate وقف بسبب تحذير، أو الداتابيز اتحدثت بإيد).
    /// كل جملة SQL هنا آمنة تتنفذ أكتر من مرة (IF NOT EXISTS)،
    /// وبعدها بنسجل الـ migrations في __EFMigrationsHistory عشان EF ما يحاولش يطبّقها تاني.
    /// </summary>
    public static class SchemaGuard
    {
        private const string ProductVersion = "10.0.14";

        private static readonly (string Id, string[] Sql)[] Steps =
        {
            ("20261130120000_AddOffersPlanChangesExpenseShift", new[]
            {
                // Expenses: طريقة الدفع + وردية الدرج
                @"IF COL_LENGTH('Expenses','PaymentMethod') IS NULL ALTER TABLE [Expenses] ADD [PaymentMethod] nvarchar(30) NULL;",
                @"IF COL_LENGTH('Expenses','CashShiftId') IS NULL ALTER TABLE [Expenses] ADD [CashShiftId] int NULL;",
                @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Expenses_CashShiftId' AND object_id = OBJECT_ID('Expenses'))
                    CREATE INDEX [IX_Expenses_CashShiftId] ON [Expenses]([CashShiftId]);",
                @"IF OBJECT_ID('FK_Expenses_CashShifts_CashShiftId','F') IS NULL
                    ALTER TABLE [Expenses] ADD CONSTRAINT [FK_Expenses_CashShifts_CashShiftId]
                    FOREIGN KEY ([CashShiftId]) REFERENCES [CashShifts]([Id]);",

                // العروض
                @"IF OBJECT_ID('PlanOffers','U') IS NULL
                  CREATE TABLE [PlanOffers] (
                    [Id] int NOT NULL IDENTITY(1,1),
                    [Name] nvarchar(100) NOT NULL,
                    [PlanId] int NULL,
                    [DiscountType] nvarchar(10) NOT NULL,
                    [Value] decimal(18,2) NOT NULL,
                    [StartDate] date NOT NULL,
                    [EndDate] date NOT NULL,
                    [IsActive] bit NOT NULL,
                    [CreatedAt] datetime2 NOT NULL,
                    [StaffName] nvarchar(200) NOT NULL,
                    CONSTRAINT [PK_PlanOffers] PRIMARY KEY ([Id]),
                    CONSTRAINT [FK_PlanOffers_Plans_PlanId] FOREIGN KEY ([PlanId]) REFERENCES [Plans]([Id])
                  );",
                @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_PlanOffers_PlanId' AND object_id = OBJECT_ID('PlanOffers'))
                    CREATE INDEX [IX_PlanOffers_PlanId] ON [PlanOffers]([PlanId]);",
                @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_PlanOffers_StartDate_EndDate' AND object_id = OBJECT_ID('PlanOffers'))
                    CREATE INDEX [IX_PlanOffers_StartDate_EndDate] ON [PlanOffers]([StartDate],[EndDate]);",

                // الاشتراك: العرض والخصم
                @"IF COL_LENGTH('Subscriptions','OfferId') IS NULL ALTER TABLE [Subscriptions] ADD [OfferId] int NULL;",
                @"IF COL_LENGTH('Subscriptions','DiscountAmount') IS NULL ALTER TABLE [Subscriptions] ADD [DiscountAmount] decimal(18,2) NOT NULL CONSTRAINT [DF_Subscriptions_DiscountAmount] DEFAULT 0;",
                @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Subscriptions_OfferId' AND object_id = OBJECT_ID('Subscriptions'))
                    CREATE INDEX [IX_Subscriptions_OfferId] ON [Subscriptions]([OfferId]);",
                @"IF OBJECT_ID('FK_Subscriptions_PlanOffers_OfferId','F') IS NULL
                    ALTER TABLE [Subscriptions] ADD CONSTRAINT [FK_Subscriptions_PlanOffers_OfferId]
                    FOREIGN KEY ([OfferId]) REFERENCES [PlanOffers]([Id]);",

                // سجل تغيير الباقة
                @"IF OBJECT_ID('SubscriptionPlanChanges','U') IS NULL
                  CREATE TABLE [SubscriptionPlanChanges] (
                    [Id] int NOT NULL IDENTITY(1,1),
                    [SubscriptionId] int NOT NULL,
                    [Type] nvarchar(20) NOT NULL,
                    [OldPlanId] int NOT NULL,
                    [NewPlanId] int NOT NULL,
                    [OldPrice] decimal(18,2) NOT NULL,
                    [NewPrice] decimal(18,2) NOT NULL,
                    [OldEndDate] date NOT NULL,
                    [NewEndDate] date NOT NULL,
                    [OldTotalSessions] int NULL,
                    [NewTotalSessions] int NULL,
                    [Notes] nvarchar(300) NULL,
                    [Date] datetime2 NOT NULL,
                    [StaffName] nvarchar(200) NOT NULL,
                    CONSTRAINT [PK_SubscriptionPlanChanges] PRIMARY KEY ([Id]),
                    CONSTRAINT [FK_SubscriptionPlanChanges_Subscriptions_SubscriptionId] FOREIGN KEY ([SubscriptionId])
                      REFERENCES [Subscriptions]([Id]) ON DELETE CASCADE
                  );",
                @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SubscriptionPlanChanges_SubscriptionId' AND object_id = OBJECT_ID('SubscriptionPlanChanges'))
                    CREATE INDEX [IX_SubscriptionPlanChanges_SubscriptionId] ON [SubscriptionPlanChanges]([SubscriptionId]);",
            }),

            ("20261130150000_AddLeadsAndPlanDurationUnit", new[]
            {
                // مدة الباقة بالأيام/الأسابيع/الشهور (القديمة = شهور)
                @"IF COL_LENGTH('Plans','DurationUnit') IS NULL ALTER TABLE [Plans] ADD [DurationUnit] nvarchar(10) NOT NULL CONSTRAINT [DF_Plans_DurationUnit] DEFAULT N'Month';",

                // العملاء المحتملين
                @"IF OBJECT_ID('Leads','U') IS NULL
                  CREATE TABLE [Leads] (
                    [Id] int NOT NULL IDENTITY(1,1),
                    [Name] nvarchar(100) NOT NULL,
                    [Phone] nvarchar(20) NOT NULL,
                    [Gender] tinyint NULL,
                    [Source] nvarchar(20) NOT NULL,
                    [Status] nvarchar(20) NOT NULL,
                    [InterestedPlanId] int NULL,
                    [Notes] nvarchar(500) NULL,
                    [NextFollowUp] date NULL,
                    [LostReason] nvarchar(200) NULL,
                    [ConvertedTraineeId] int NULL,
                    [CreatedAt] datetime2 NOT NULL,
                    [LastContactAt] datetime2 NULL,
                    [StaffName] nvarchar(200) NOT NULL,
                    CONSTRAINT [PK_Leads] PRIMARY KEY ([Id]),
                    CONSTRAINT [FK_Leads_Plans_InterestedPlanId] FOREIGN KEY ([InterestedPlanId]) REFERENCES [Plans]([Id])
                  );",
                @"IF OBJECT_ID('LeadActivities','U') IS NULL
                  CREATE TABLE [LeadActivities] (
                    [Id] int NOT NULL IDENTITY(1,1),
                    [LeadId] int NOT NULL,
                    [Date] datetime2 NOT NULL,
                    [Type] nvarchar(20) NOT NULL,
                    [Note] nvarchar(500) NULL,
                    [StaffName] nvarchar(200) NOT NULL,
                    CONSTRAINT [PK_LeadActivities] PRIMARY KEY ([Id]),
                    CONSTRAINT [FK_LeadActivities_Leads_LeadId] FOREIGN KEY ([LeadId]) REFERENCES [Leads]([Id]) ON DELETE CASCADE
                  );",
                @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_LeadActivities_LeadId' AND object_id = OBJECT_ID('LeadActivities'))
                    CREATE INDEX [IX_LeadActivities_LeadId] ON [LeadActivities]([LeadId]);",
                @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Leads_InterestedPlanId' AND object_id = OBJECT_ID('Leads'))
                    CREATE INDEX [IX_Leads_InterestedPlanId] ON [Leads]([InterestedPlanId]);",
                @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Leads_Phone' AND object_id = OBJECT_ID('Leads'))
                    CREATE INDEX [IX_Leads_Phone] ON [Leads]([Phone]);",
                @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Leads_Status_NextFollowUp' AND object_id = OBJECT_ID('Leads'))
                    CREATE INDEX [IX_Leads_Status_NextFollowUp] ON [Leads]([Status],[NextFollowUp]);",
            }),

            //(MachinePublicFieldsMigration.Id, MachinePublicFieldsMigration.Sql),
        };

        public static async Task EnsureAsync(AppDbContext context, ILogger logger)
        {
            // query واحدة: الخطوات اللي اتسجلت قبل كده بنتخطاها (بدل ~30 جملة SQL مع كل تشغيل)
            var applied = new HashSet<string>(await context.Database.GetAppliedMigrationsAsync());

            foreach (var (id, statements) in Steps)
            {
                if (applied.Contains(id)) continue;

                foreach (var sql in statements)
                {
#pragma warning disable EF1002 // SQL ثابت من الكود
                    await context.Database.ExecuteSqlRawAsync(sql);
#pragma warning restore EF1002
                }

                // نسجّل الـ migration كمتطبقة لو مش متسجلة (عشان Migrate بعد كده ما يحاولش يعمل الجداول تاني)
                var inserted = await context.Database.ExecuteSqlRawAsync(
                    @"IF OBJECT_ID('__EFMigrationsHistory','U') IS NOT NULL
                      AND NOT EXISTS (SELECT 1 FROM [__EFMigrationsHistory] WHERE [MigrationId] = {0})
                        INSERT INTO [__EFMigrationsHistory] ([MigrationId],[ProductVersion]) VALUES ({0},{1});",
                    id, ProductVersion);
                if (inserted > 0)
                    logger.LogWarning("SchemaGuard: applied schema for migration {Id} manually", id);
            }
        }
    }
}
