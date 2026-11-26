using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace gym.Migrations
{
    /// <inheritdoc />
    public partial class AddExerciseLibraryAndTemplates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "EndDate",
                table: "TrainingPlans",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Goal",
                table: "TrainingPlans",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "StartDate",
                table: "TrainingPlans",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ExerciseId",
                table: "TrainingPlanExercises",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "EndDate",
                table: "NutritionPlans",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "StartDate",
                table: "NutritionPlans",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Exercises",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    MuscleGroup = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Level = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Equipment = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    VideoUrl = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedByCaptainId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Exercises", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TrainingPlanTemplates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CaptainId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrainingPlanTemplates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TrainingPlanTemplateDays",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TrainingPlanTemplateId = table.Column<int>(type: "int", nullable: false),
                    DayOfWeek = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrainingPlanTemplateDays", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TrainingPlanTemplateDays_TrainingPlanTemplates_TrainingPlanTemplateId",
                        column: x => x.TrainingPlanTemplateId,
                        principalTable: "TrainingPlanTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TrainingPlanTemplateExercises",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TrainingPlanTemplateDayId = table.Column<int>(type: "int", nullable: false),
                    ExerciseId = table.Column<int>(type: "int", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Sets = table.Column<int>(type: "int", nullable: false),
                    Reps = table.Column<int>(type: "int", nullable: false),
                    RestSeconds = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrainingPlanTemplateExercises", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TrainingPlanTemplateExercises_TrainingPlanTemplateDays_TrainingPlanTemplateDayId",
                        column: x => x.TrainingPlanTemplateDayId,
                        principalTable: "TrainingPlanTemplateDays",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TrainingPlanTemplateDays_TrainingPlanTemplateId",
                table: "TrainingPlanTemplateDays",
                column: "TrainingPlanTemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_TrainingPlanTemplateExercises_TrainingPlanTemplateDayId",
                table: "TrainingPlanTemplateExercises",
                column: "TrainingPlanTemplateDayId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Exercises");

            migrationBuilder.DropTable(
                name: "TrainingPlanTemplateExercises");

            migrationBuilder.DropTable(
                name: "TrainingPlanTemplateDays");

            migrationBuilder.DropTable(
                name: "TrainingPlanTemplates");

            migrationBuilder.DropColumn(
                name: "EndDate",
                table: "TrainingPlans");

            migrationBuilder.DropColumn(
                name: "Goal",
                table: "TrainingPlans");

            migrationBuilder.DropColumn(
                name: "StartDate",
                table: "TrainingPlans");

            migrationBuilder.DropColumn(
                name: "ExerciseId",
                table: "TrainingPlanExercises");

            migrationBuilder.DropColumn(
                name: "EndDate",
                table: "NutritionPlans");

            migrationBuilder.DropColumn(
                name: "StartDate",
                table: "NutritionPlans");
        }
    }
}
