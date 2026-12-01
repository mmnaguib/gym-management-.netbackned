using gym.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace gym.Migrations
{
    /// <summary>
    /// الأجهزة في الصفحة العامة: صورة (اختيارية) + وصف + عرض/إخفاء.
    /// الـ SQL آمن يتنفذ أكتر من مرة (نفس الجمل في SchemaGuard).
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration(MachinePublicFieldsMigration.Id)]
    public partial class AddMachinePublicFields : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var sql in MachinePublicFieldsMigration.Sql)
                migrationBuilder.Sql(sql);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF COL_LENGTH('Machines','ImageUrl') IS NOT NULL ALTER TABLE [Machines] DROP COLUMN [ImageUrl];");
            migrationBuilder.Sql("IF COL_LENGTH('Machines','Description') IS NOT NULL ALTER TABLE [Machines] DROP COLUMN [Description];");
            migrationBuilder.Sql(@"IF COL_LENGTH('Machines','ShowOnPublicPage') IS NOT NULL
                BEGIN
                    ALTER TABLE [Machines] DROP CONSTRAINT [DF_Machines_ShowOnPublicPage];
                    ALTER TABLE [Machines] DROP COLUMN [ShowOnPublicPage];
                END");
        }
    }

    public static class MachinePublicFieldsMigration
    {
        public const string Id = "20261201120000_AddMachinePublicFields";

        public static readonly string[] Sql =
        {
            "IF COL_LENGTH('Machines','ImageUrl') IS NULL ALTER TABLE [Machines] ADD [ImageUrl] nvarchar(300) NULL;",
            "IF COL_LENGTH('Machines','Description') IS NULL ALTER TABLE [Machines] ADD [Description] nvarchar(500) NULL;",
            "IF COL_LENGTH('Machines','ShowOnPublicPage') IS NULL ALTER TABLE [Machines] ADD [ShowOnPublicPage] bit NOT NULL CONSTRAINT [DF_Machines_ShowOnPublicPage] DEFAULT CAST(1 AS bit);",
        };
    }
}
