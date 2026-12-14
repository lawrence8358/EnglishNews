using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnglishNews.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AudioAlignment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AlignerTokens",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Hash = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    DisabledAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastSeenAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlignerTokens", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LessonAudioTimings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    LessonId = table.Column<int>(type: "INTEGER", nullable: false),
                    Level = table.Column<int>(type: "INTEGER", nullable: false),
                    Voice = table.Column<string>(type: "TEXT", nullable: false),
                    AudioId = table.Column<int>(type: "INTEGER", nullable: false),
                    AudioHash = table.Column<string>(type: "TEXT", nullable: false),
                    TextHash = table.Column<string>(type: "TEXT", nullable: false),
                    SentenceStarts = table.Column<string>(type: "TEXT", nullable: false),
                    SentenceEnds = table.Column<string>(type: "TEXT", nullable: true),
                    DurationSeconds = table.Column<double>(type: "REAL", nullable: false),
                    Model = table.Column<string>(type: "TEXT", nullable: false),
                    AlgorithmVersion = table.Column<int>(type: "INTEGER", nullable: false),
                    UnmatchedSentences = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LessonAudioTimings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LessonAudioTimings_Lessons_LessonId",
                        column: x => x.LessonId,
                        principalTable: "Lessons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AlignerTokens_Hash",
                table: "AlignerTokens",
                column: "Hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LessonAudioTimings_LessonId_Level_Voice",
                table: "LessonAudioTimings",
                columns: new[] { "LessonId", "Level", "Voice" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AlignerTokens");

            migrationBuilder.DropTable(
                name: "LessonAudioTimings");
        }
    }
}
