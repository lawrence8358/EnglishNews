using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnglishNews.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class WordChoiceOptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Options",
                table: "ExerciseQuestions",
                type: "TEXT",
                nullable: false,
                defaultValue: "[]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Options",
                table: "ExerciseQuestions");
        }
    }
}
