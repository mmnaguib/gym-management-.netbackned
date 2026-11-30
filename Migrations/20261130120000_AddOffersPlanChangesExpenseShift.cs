using System;
using gym.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace gym.Migrations
{
    /// <summary>
    /// - Expenses: طريقة الدفع + ربط المصروف الكاش بوردية الدرج
    /// - PlanOffers: عروض الباقات لفترة محددة
    /// - Subscriptions: العرض المطبق وقيمة الخصم
    /// - SubscriptionPlanChanges: سجل ترقية/تخفيض الباقة
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261130120000_AddOffersPlanChangesExpenseShift")]
    public partial class AddOffersPlanChangesExpenseShift : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ===== Expenses =====
            migrationBuilder.AddColumn<string>(
                name: "PaymentMethod",
                table: "Expenses",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CashShiftId",
                table: "Expenses",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_CashShiftId",
                table: "Expenses",
                column: "CashShiftId");

            migrationBuilder.AddForeignKey(
                name: "FK_Expenses_CashShifts_CashShiftId",
                table: "Expenses",
                column: "CashShiftId",
                principalTable: "CashShifts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // ===== PlanOffers =====
            migrationBuilder.CreateTable(
                name: "PlanOffers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    PlanId = table.Column<int>(type: "int", nullable: true),
                    DiscountType = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Value = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    StaffName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanOffers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlanOffers_Plans_PlanId",
                        column: x => x.PlanId,
                        principalTable: "Plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlanOffers_PlanId",
                table: "PlanOffers",
                column: "PlanId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanOffers_StartDate_EndDate",
                table: "PlanOffers",
                columns: new[] { "StartDate", "EndDate" });

            // ===== Subscriptions =====
            migrationBuilder.AddColumn<int>(
                name: "OfferId",
                table: "Subscriptions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountAmount",
                table: "Subscriptions",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateIndex(
                name: "IX_Subscriptions_OfferId",
                table: "Subscriptions",
                column: "OfferId");

            migrationBuilder.AddForeignKey(
                name: "FK_Subscriptions_PlanOffers_OfferId",
                table: "Subscriptions",
                column: "OfferId",
                principalTable: "PlanOffers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // ===== SubscriptionPlanChanges =====
            migrationBuilder.CreateTable(
                name: "SubscriptionPlanChanges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SubscriptionId = table.Column<int>(type: "int", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    OldPlanId = table.Column<int>(type: "int", nullable: false),
                    NewPlanId = table.Column<int>(type: "int", nullable: false),
                    OldPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    NewPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    OldEndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    NewEndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OldTotalSessions = table.Column<int>(type: "int", nullable: true),
                    NewTotalSessions = table.Column<int>(type: "int", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Date = table.Column<DateTime>(type: "datetime2", nullable: false),
                    StaffName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionPlanChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SubscriptionPlanChanges_Subscriptions_SubscriptionId",
                        column: x => x.SubscriptionId,
                        principalTable: "Subscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionPlanChanges_SubscriptionId",
                table: "SubscriptionPlanChanges",
                column: "SubscriptionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Subscriptions_PlanOffers_OfferId",
                table: "Subscriptions");

            migrationBuilder.DropTable(
                name: "SubscriptionPlanChanges");

            migrationBuilder.DropTable(
                name: "PlanOffers");

            migrationBuilder.DropIndex(
                name: "IX_Subscriptions_OfferId",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "OfferId",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "DiscountAmount",
                table: "Subscriptions");

            migrationBuilder.DropForeignKey(
                name: "FK_Expenses_CashShifts_CashShiftId",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_CashShiftId",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "CashShiftId",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "PaymentMethod",
                table: "Expenses");
        }
    }
}
