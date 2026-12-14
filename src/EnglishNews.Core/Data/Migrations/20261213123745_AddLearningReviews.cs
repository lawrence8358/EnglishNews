using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnglishNews.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLearningReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LearningReviews",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    MemberId = table.Column<int>(type: "INTEGER", nullable: false),
                    ReviewedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Source = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    CorrectCount = table.Column<int>(type: "INTEGER", nullable: false),
                    QuestionCount = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LearningReviews", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LearningReviews_Members_MemberId",
                        column: x => x.MemberId,
                        principalTable: "Members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // 舊作答回填一次；無答案的題目排除分母，保留當時已保存的答對數。
            migrationBuilder.Sql("""
                INSERT INTO LearningReviews (MemberId, ReviewedAt, Source, CorrectCount, QuestionCount)
                SELECT a.MemberId, a.SubmittedAt, 'exercise', a.CorrectCount,
                    MAX(a.CorrectCount, MIN(a.QuestionCount, (SELECT COUNT(*) FROM ExerciseQuestions q
                        WHERE q.ExerciseId = a.ExerciseId AND json_array_length(q.Answers) > 0)))
                FROM ExerciseAttempts a;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_LearningReviews_MemberId_ReviewedAt",
                table: "LearningReviews",
                columns: new[] { "MemberId", "ReviewedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LearningReviews");
        }
    }
}

