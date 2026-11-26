using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TestPlatform.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRunStatusReason : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "StatusReason",
                table: "Runs",
                type: "TEXT",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StatusReason",
                table: "Runs");
        }
    }
}
