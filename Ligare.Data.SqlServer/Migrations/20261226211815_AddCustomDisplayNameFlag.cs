using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ligare.Data.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomDisplayNameFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "HasCustomDisplayName",
                table: "AspNetUsers",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HasCustomDisplayName",
                table: "AspNetUsers");
        }
    }
}
