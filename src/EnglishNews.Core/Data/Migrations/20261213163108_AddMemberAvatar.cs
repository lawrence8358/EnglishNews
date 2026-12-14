using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnglishNews.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddMemberAvatar : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AvatarIndex",
                table: "Members",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
            migrationBuilder.Sql("UPDATE Members SET AvatarIndex = (Id - 1) % 3");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AvatarIndex",
                table: "Members");
        }
    }
}
