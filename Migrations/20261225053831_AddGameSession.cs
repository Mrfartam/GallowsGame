using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GallowsGame.Migrations
{
    /// <inheritdoc />
    public partial class AddGameSession : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GameSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    WordId = table.Column<Guid>(type: "uuid", nullable: false),
                    GuessedLetters = table.Column<string>(type: "text", nullable: false),
                    WrongLetters = table.Column<string>(type: "text", nullable: false),
                    OpenedIndexes = table.Column<int[]>(type: "integer[]", nullable: false),
                    MistakesCount = table.Column<int>(type: "integer", nullable: false),
                    MaxMistakes = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameSessions", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GameSessions");
        }
    }
}
