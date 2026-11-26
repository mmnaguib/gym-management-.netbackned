using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace gym.Migrations
{
    /// <inheritdoc />
    public partial class addPaymentsToTrainee : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TraineeId1",
                table: "Payments",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Payments_TraineeId1",
                table: "Payments",
                column: "TraineeId1");

            migrationBuilder.AddForeignKey(
                name: "FK_Payments_Trainees_TraineeId1",
                table: "Payments",
                column: "TraineeId1",
                principalTable: "Trainees",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Payments_Trainees_TraineeId1",
                table: "Payments");

            migrationBuilder.DropIndex(
                name: "IX_Payments_TraineeId1",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "TraineeId1",
                table: "Payments");
        }
    }
}
