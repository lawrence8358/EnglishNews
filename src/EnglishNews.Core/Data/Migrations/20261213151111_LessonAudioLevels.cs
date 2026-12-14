using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnglishNews.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class LessonAudioLevels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_LessonAudios_LessonId_Kind",
                table: "LessonAudios");

            migrationBuilder.AddColumn<int>(
                name: "Level",
                table: "LessonAudios",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            // 既有的音檔都是主課程頁（Easier 課 Level 3、Harder 課 Level 6）的
            migrationBuilder.Sql(
                "UPDATE \"LessonAudios\" SET \"Level\" = CASE (SELECT \"Difficulty\" FROM \"Lessons\" WHERE \"Lessons\".\"Id\" = \"LessonAudios\".\"LessonId\") WHEN 'Easier' THEN 3 ELSE 6 END;");

            migrationBuilder.CreateIndex(
                name: "IX_LessonAudios_LessonId_Level_Kind",
                table: "LessonAudios",
                columns: new[] { "LessonId", "Level", "Kind" },
                unique: true);

            // 已經同步過的課程只有主課程頁的音檔，沒有其他難度（Level 0–2、4–5）的：改回 Pending，下次同步補抓
            // （只補缺的，已保存的頁面與已下載的檔案不重抓）
            migrationBuilder.Sql("UPDATE \"Lessons\" SET \"MediaStatus\" = 'Pending' WHERE \"MediaStatus\" = 'Ready';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 舊版一種音檔只能有一筆：只留主課程頁的
            migrationBuilder.Sql("DELETE FROM \"LessonAudios\" WHERE \"Level\" NOT IN (3, 6);");

            migrationBuilder.DropIndex(
                name: "IX_LessonAudios_LessonId_Level_Kind",
                table: "LessonAudios");

            migrationBuilder.DropColumn(
                name: "Level",
                table: "LessonAudios");

            migrationBuilder.CreateIndex(
                name: "IX_LessonAudios_LessonId_Kind",
                table: "LessonAudios",
                columns: new[] { "LessonId", "Kind" },
                unique: true);
        }
    }
}
