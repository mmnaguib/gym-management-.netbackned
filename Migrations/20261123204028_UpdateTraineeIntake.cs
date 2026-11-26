using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace gym.Migrations
{
    /// <inheritdoc />
    public partial class UpdateTraineeIntake : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ActivityLevel",
                table: "TraineeIntakes",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExperienceLevel",
                table: "TraineeIntakes",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FoodAllergies",
                table: "TraineeIntakes",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Injuries",
                table: "TraineeIntakes",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MealsPerDay",
                table: "TraineeIntakes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PrimaryGoal",
                table: "TraineeIntakes",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SleepHours",
                table: "TraineeIntakes",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WorkoutDaysPerWeek",
                table: "TraineeIntakes",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TraineeIntakes_TraineeId",
                table: "TraineeIntakes",
                column: "TraineeId");

            migrationBuilder.AddForeignKey(
                name: "FK_TraineeIntakes_Trainees_TraineeId",
                table: "TraineeIntakes",
                column: "TraineeId",
                principalTable: "Trainees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TraineeIntakes_Trainees_TraineeId",
                table: "TraineeIntakes");

            migrationBuilder.DropIndex(
                name: "IX_TraineeIntakes_TraineeId",
                table: "TraineeIntakes");

            migrationBuilder.DropColumn(
                name: "ActivityLevel",
                table: "TraineeIntakes");

            migrationBuilder.DropColumn(
                name: "ExperienceLevel",
                table: "TraineeIntakes");

            migrationBuilder.DropColumn(
                name: "FoodAllergies",
                table: "TraineeIntakes");

            migrationBuilder.DropColumn(
                name: "Injuries",
                table: "TraineeIntakes");

            migrationBuilder.DropColumn(
                name: "MealsPerDay",
                table: "TraineeIntakes");

            migrationBuilder.DropColumn(
                name: "PrimaryGoal",
                table: "TraineeIntakes");

            migrationBuilder.DropColumn(
                name: "SleepHours",
                table: "TraineeIntakes");

            migrationBuilder.DropColumn(
                name: "WorkoutDaysPerWeek",
                table: "TraineeIntakes");
        }
    }
}
