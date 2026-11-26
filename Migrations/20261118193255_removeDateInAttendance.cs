using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace gym.Migrations
{
    /// <inheritdoc />
    public partial class removeDateInAttendance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Attendance_TraineeId_Date",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "Date",
                table: "Attendance");

            migrationBuilder.CreateIndex(
                name: "IX_Attendance_TraineeId_CheckInTime",
                table: "Attendance",
                columns: new[] { "TraineeId", "CheckInTime" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Attendance_TraineeId_CheckInTime",
                table: "Attendance");

            migrationBuilder.AddColumn<DateOnly>(
                name: "Date",
                table: "Attendance",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.CreateIndex(
                name: "IX_Attendance_TraineeId_Date",
                table: "Attendance",
                columns: new[] { "TraineeId", "Date" },
                unique: true);
        }
    }
}
