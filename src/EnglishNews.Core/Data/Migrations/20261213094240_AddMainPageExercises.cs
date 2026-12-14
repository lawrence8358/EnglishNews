using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnglishNews.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddMainPageExercises : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AnswerProblem",
                table: "Exercises",
                type: "TEXT",
                maxLength: 1000,
                nullable: true);

            // 既有的課程補上主課程頁的練習：練習狀態改回 Pending，下次同步用已保存的主課程頁解析（只需要下載 PDF）
            migrationBuilder.Sql("UPDATE \"Lessons\" SET \"ExerciseStatus\" = 'Pending' WHERE \"ExerciseStatus\" = 'Ready';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AnswerProblem",
                table: "Exercises");
        }
    }
}
