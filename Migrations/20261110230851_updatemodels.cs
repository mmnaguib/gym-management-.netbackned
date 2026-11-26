using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace gym.Migrations
{
    /// <inheritdoc />
    public partial class updatemodels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Payments_Plans_PlanId",
                table: "Payments");

            migrationBuilder.RenameColumn(
                name: "PricePaid",
                table: "Subscriptions",
                newName: "Price");

            migrationBuilder.RenameColumn(
                name: "PlanId",
                table: "Payments",
                newName: "SubscriptionId");

            migrationBuilder.RenameIndex(
                name: "IX_Payments_PlanId",
                table: "Payments",
                newName: "IX_Payments_SubscriptionId");

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "Payments",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddForeignKey(
                name: "FK_Payments_Subscriptions_SubscriptionId",
                table: "Payments",
                column: "SubscriptionId",
                principalTable: "Subscriptions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Payments_Subscriptions_SubscriptionId",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "Payments");

            migrationBuilder.RenameColumn(
                name: "Price",
                table: "Subscriptions",
                newName: "PricePaid");

            migrationBuilder.RenameColumn(
                name: "SubscriptionId",
                table: "Payments",
                newName: "PlanId");

            migrationBuilder.RenameIndex(
                name: "IX_Payments_SubscriptionId",
                table: "Payments",
                newName: "IX_Payments_PlanId");

            migrationBuilder.AddForeignKey(
                name: "FK_Payments_Plans_PlanId",
                table: "Payments",
                column: "PlanId",
                principalTable: "Plans",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
