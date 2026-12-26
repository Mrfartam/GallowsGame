using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GallowsGame.Migrations
{
    public partial class ReworkRoomsSecurityAndOutbox : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(name: "FK_Challenges_Words_WordId", table: "Challenges");
            migrationBuilder.DropForeignKey(name: "FK_Rooms_Users_CreatorId", table: "Rooms");
            migrationBuilder.DropForeignKey(name: "FK_Rooms_Words_WordId", table: "Rooms");

            migrationBuilder.AddColumn<bool>(
                name: "IsBanned", table: "Users", type: "boolean", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<string>(
                name: "NormalizedName", table: "Users", type: "text", nullable: true);
            migrationBuilder.Sql("UPDATE \"Users\" SET \"IsBanned\" = TRUE, \"Role\" = 'User' WHERE \"Role\" = 'Banned';");
            migrationBuilder.Sql("UPDATE \"Users\" SET \"NormalizedName\" = upper(\"Name\") WHERE \"NormalizedName\" IS NULL;");
            migrationBuilder.AlterColumn<string>(
                name: "NormalizedName", table: "Users", type: "text", nullable: false,
                oldClrType: typeof(string), oldType: "text", oldNullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAtUtc", table: "Rooms", type: "timestamp with time zone",
                nullable: false, defaultValueSql: "CURRENT_TIMESTAMP");

            migrationBuilder.AddColumn<Guid>(
                name: "RoomId", table: "GameSessions", type: "uuid", nullable: true);
            migrationBuilder.Sql("UPDATE \"GameSessions\" SET \"GuessedLetters\" = upper(\"GuessedLetters\"), \"WrongLetters\" = upper(\"WrongLetters\");");
            migrationBuilder.DropColumn(name: "OpenedIndexes", table: "GameSessions");

            migrationBuilder.CreateIndex(
                name: "IX_Users_NormalizedName", table: "Users", column: "NormalizedName", unique: true);
            migrationBuilder.CreateIndex(
                name: "IX_Challenges_Date", table: "Challenges", column: "Date", unique: true);
            migrationBuilder.CreateIndex(
                name: "IX_GameSessions_RoomId", table: "GameSessions", column: "RoomId");
            migrationBuilder.CreateIndex(
                name: "IX_GameSessions_WordId", table: "GameSessions", column: "WordId");
            migrationBuilder.CreateIndex(
                name: "IX_GameSessions_RoomId_UserId", table: "GameSessions",
                columns: new[] { "RoomId", "UserId" }, unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Challenges_Words_WordId", table: "Challenges", column: "WordId",
                principalTable: "Words", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(
                name: "FK_Rooms_Users_CreatorId", table: "Rooms", column: "CreatorId",
                principalTable: "Users", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(
                name: "FK_Rooms_Words_WordId", table: "Rooms", column: "WordId",
                principalTable: "Words", principalColumn: "Id", onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_GameSessions_Users_UserId", table: "GameSessions", column: "UserId",
                principalTable: "Users", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(
                name: "FK_GameSessions_Words_WordId", table: "GameSessions", column: "WordId",
                principalTable: "Words", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(
                name: "FK_GameSessions_Rooms_RoomId", table: "GameSessions", column: "RoomId",
                principalTable: "Rooms", principalColumn: "Id", onDelete: ReferentialAction.Cascade);

            migrationBuilder.CreateTable(
                name: "OutboxMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Topic = table.Column<string>(type: "text", nullable: false),
                    MessageKey = table.Column<string>(type: "text", nullable: false),
                    AggregateVersion = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    Payload = table.Column<string>(type: "text", nullable: true),
                    IsTombstone = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    NextAttemptAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ProcessedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    LastError = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table => table.PrimaryKey("PK_OutboxMessages", x => x.Id));

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_MessageKey_AggregateVersion", table: "OutboxMessages", columns: new[] { "MessageKey", "AggregateVersion" });
            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_ProcessedAtUtc_NextAttemptAtUtc_CreatedAtUtc",
                table: "OutboxMessages", columns: new[] { "ProcessedAtUtc", "NextAttemptAtUtc", "CreatedAtUtc" });

            migrationBuilder.CreateTable(
                name: "RoomDeletionNotices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    RoomId = table.Column<Guid>(type: "uuid", nullable: false),
                    Word = table.Column<string>(type: "text", nullable: false),
                    DeletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DeletedByAdmin = table.Column<bool>(type: "boolean", nullable: false),
                    AcknowledgedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoomDeletionNotices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RoomDeletionNotices_Users_UserId", column: x => x.UserId,
                        principalTable: "Users", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RoomDeletionNotices_UserId_AcknowledgedAtUtc_DeletedAtUtc",
                table: "RoomDeletionNotices", columns: new[] { "UserId", "AcknowledgedAtUtc", "DeletedAtUtc" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "OutboxMessages");
            migrationBuilder.DropTable(name: "RoomDeletionNotices");

            migrationBuilder.DropForeignKey(name: "FK_GameSessions_Users_UserId", table: "GameSessions");
            migrationBuilder.DropForeignKey(name: "FK_GameSessions_Words_WordId", table: "GameSessions");
            migrationBuilder.DropForeignKey(name: "FK_GameSessions_Rooms_RoomId", table: "GameSessions");
            migrationBuilder.DropForeignKey(name: "FK_Challenges_Words_WordId", table: "Challenges");
            migrationBuilder.DropForeignKey(name: "FK_Rooms_Users_CreatorId", table: "Rooms");
            migrationBuilder.DropForeignKey(name: "FK_Rooms_Words_WordId", table: "Rooms");

            migrationBuilder.DropIndex(name: "IX_Challenges_Date", table: "Challenges");
            migrationBuilder.DropIndex(name: "IX_Users_NormalizedName", table: "Users");
            migrationBuilder.DropIndex(name: "IX_GameSessions_RoomId", table: "GameSessions");
            migrationBuilder.DropIndex(name: "IX_GameSessions_WordId", table: "GameSessions");
            migrationBuilder.DropIndex(name: "IX_GameSessions_RoomId_UserId", table: "GameSessions");

            migrationBuilder.DropColumn(name: "IsBanned", table: "Users");
            migrationBuilder.DropColumn(name: "NormalizedName", table: "Users");
            migrationBuilder.DropColumn(name: "CreatedAtUtc", table: "Rooms");
            migrationBuilder.DropColumn(name: "RoomId", table: "GameSessions");
            migrationBuilder.AddColumn<int[]>(
                name: "OpenedIndexes", table: "GameSessions", type: "integer[]", nullable: false, defaultValue: Array.Empty<int>());

            migrationBuilder.AddForeignKey(
                name: "FK_Challenges_Words_WordId", table: "Challenges", column: "WordId",
                principalTable: "Words", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            migrationBuilder.AddForeignKey(
                name: "FK_Rooms_Users_CreatorId", table: "Rooms", column: "CreatorId",
                principalTable: "Users", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            migrationBuilder.AddForeignKey(
                name: "FK_Rooms_Words_WordId", table: "Rooms", column: "WordId",
                principalTable: "Words", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
        }
    }
}
