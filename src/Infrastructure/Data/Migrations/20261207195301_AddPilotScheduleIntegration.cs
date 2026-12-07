using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPilotScheduleIntegration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Sector",
                table: "Rooms",
                type: "varchar(50)",
                unicode: false,
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(10)",
                oldUnicode: false,
                oldMaxLength: 10);

            migrationBuilder.AddColumn<int>(
                name: "Attempts",
                table: "NotificationOutbox",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastFailureAt",
                table: "NotificationOutbox",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PostgraduateCohort",
                table: "CourseSections",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PostgraduateModality",
                table: "CourseSections",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PostgraduateStudentType",
                table: "CourseSections",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LoanUsername",
                table: "ActivityOccurrences",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModuleCode",
                table: "ActivityOccurrences",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ExternalActivityOccurrences",
                columns: table => new
                {
                    Source = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                    ExternalKey = table.Column<string>(type: "varchar(150)", unicode: false, maxLength: 150, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    OccurrenceId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalActivityOccurrences", x => new { x.Source, x.ExternalKey });
                    table.ForeignKey(
                        name: "FK_ExternalActivityOccurrences_ActivityOccurrences_OccurrenceId",
                        column: x => x.OccurrenceId,
                        principalTable: "ActivityOccurrences",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoanUsers",
                columns: table => new
                {
                    Username = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Active = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanUsers", x => x.Username);
                });

            migrationBuilder.CreateTable(
                name: "ScheduleModules",
                columns: table => new
                {
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Start = table.Column<TimeOnly>(type: "time", nullable: false),
                    End = table.Column<TimeOnly>(type: "time", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScheduleModules", x => new { x.Date, x.Code });
                    table.CheckConstraint("CK_ScheduleModules_Hours", "[End] > [Start]");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExternalActivityOccurrences_OccurrenceId",
                table: "ExternalActivityOccurrences",
                column: "OccurrenceId",
                unique: true,
                filter: "[OccurrenceId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExternalActivityOccurrences");

            migrationBuilder.DropTable(
                name: "LoanUsers");

            migrationBuilder.DropTable(
                name: "ScheduleModules");

            migrationBuilder.DropColumn(
                name: "Attempts",
                table: "NotificationOutbox");

            migrationBuilder.DropColumn(
                name: "LastFailureAt",
                table: "NotificationOutbox");

            migrationBuilder.DropColumn(
                name: "PostgraduateCohort",
                table: "CourseSections");

            migrationBuilder.DropColumn(
                name: "PostgraduateModality",
                table: "CourseSections");

            migrationBuilder.DropColumn(
                name: "PostgraduateStudentType",
                table: "CourseSections");

            migrationBuilder.DropColumn(
                name: "LoanUsername",
                table: "ActivityOccurrences");

            migrationBuilder.DropColumn(
                name: "ModuleCode",
                table: "ActivityOccurrences");

            migrationBuilder.AlterColumn<string>(
                name: "Sector",
                table: "Rooms",
                type: "varchar(10)",
                unicode: false,
                maxLength: 10,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(50)",
                oldUnicode: false,
                oldMaxLength: 50);
        }
    }
}
