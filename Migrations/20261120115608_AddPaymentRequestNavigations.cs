using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace gym.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentRequestNavigations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_PaymentRequests_SubscriptionId",
                table: "PaymentRequests",
                column: "SubscriptionId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentRequests_TraineeId",
                table: "PaymentRequests",
                column: "TraineeId");

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentRequests_Subscriptions_SubscriptionId",
                table: "PaymentRequests",
                column: "SubscriptionId",
                principalTable: "Subscriptions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentRequests_Trainees_TraineeId",
                table: "PaymentRequests",
                column: "TraineeId",
                principalTable: "Trainees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PaymentRequests_Subscriptions_SubscriptionId",
                table: "PaymentRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_PaymentRequests_Trainees_TraineeId",
                table: "PaymentRequests");

            migrationBuilder.DropIndex(
                name: "IX_PaymentRequests_SubscriptionId",
                table: "PaymentRequests");

            migrationBuilder.DropIndex(
                name: "IX_PaymentRequests_TraineeId",
                table: "PaymentRequests");
        }
    }
}
