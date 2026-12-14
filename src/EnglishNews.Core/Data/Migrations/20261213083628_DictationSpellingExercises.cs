using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnglishNews.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class DictationSpellingExercises : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AudioPath",
                table: "Exercises",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "After",
                table: "ExerciseQuestions",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "AudioPath",
                table: "ExerciseQuestions",
                type: "TEXT",
                nullable: true);

            // 已經同步過的課程沒有聽寫、拼字與去掉字母還原：改回 Pending，下次同步補抓（只補缺的，已保存的頁面與檔案不重抓）
            migrationBuilder.Sql("UPDATE \"Lessons\" SET \"ExerciseStatus\" = 'Pending' WHERE \"ExerciseStatus\" = 'Ready';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AudioPath",
                table: "Exercises");

            migrationBuilder.DropColumn(
                name: "After",
                table: "ExerciseQuestions");

            migrationBuilder.DropColumn(
                name: "AudioPath",
                table: "ExerciseQuestions");
        }
    }
}
