using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnglishNews.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddQuestionSuffix : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Suffix",
                table: "ExerciseQuestions",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            // 新增了冠詞、介系詞、重組句子三種練習：已整理過練習的課程改回「尚未抓取」，
            // 下次同步時補抓新練習頁（已保存的練習頁不會重抓）
            migrationBuilder.Sql("UPDATE \"Lessons\" SET \"ExerciseStatus\" = 'Pending' WHERE \"ExerciseStatus\" = 'Ready'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Suffix",
                table: "ExerciseQuestions");
        }
    }
}
