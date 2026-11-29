using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace gym.Migrations
{
    /// <summary>
    /// بيشيل العمود الزيادة TraineeId1 من جدول Payments.
    /// كان بيتعمل لأن علاقة Payment → Trainee كانت متعرفة من غير Trainee.Payments،
    /// فـ EF كان عامل علاقة تانية بعمود ظل (shadow) اسمه TraineeId1.
    /// </summary>
    public partial class FixPaymentTraineeRelation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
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

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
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
    }
}
