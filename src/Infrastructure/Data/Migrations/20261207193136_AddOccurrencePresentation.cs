using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddOccurrencePresentation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "ActivityOccurrences",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Published",
                table: "ActivityOccurrences",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Title",
                table: "ActivityOccurrences",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE occurrence
                SET occurrence.Title = activity.Title,
                    occurrence.Description = activity.Description,
                    occurrence.Published = activity.Published
                FROM dbo.ActivityOccurrences AS occurrence
                INNER JOIN dbo.Activities AS activity ON activity.Id = occurrence.ActivityId;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Description",
                table: "ActivityOccurrences");

            migrationBuilder.DropColumn(
                name: "Published",
                table: "ActivityOccurrences");

            migrationBuilder.DropColumn(
                name: "Title",
                table: "ActivityOccurrences");
        }
    }
}
