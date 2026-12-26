using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GallowsGame.Migrations
{
    /// <inheritdoc />
    public partial class AddDailyChallengeSession : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DailyChallengeId",
                table: "GameSessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_GameSessions_DailyChallengeId",
                table: "GameSessions",
                column: "DailyChallengeId");

            migrationBuilder.CreateIndex(
                name: "IX_GameSessions_UserId_DailyChallengeId",
                table: "GameSessions",
                columns: new[] { "UserId", "DailyChallengeId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_GameSessions_Challenges_DailyChallengeId",
                table: "GameSessions",
                column: "DailyChallengeId",
                principalTable: "Challenges",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_GameSessions_Challenges_DailyChallengeId",
                table: "GameSessions");

            migrationBuilder.DropIndex(
                name: "IX_GameSessions_DailyChallengeId",
                table: "GameSessions");

            migrationBuilder.DropIndex(
                name: "IX_GameSessions_UserId_DailyChallengeId",
                table: "GameSessions");

            migrationBuilder.DropColumn(
                name: "DailyChallengeId",
                table: "GameSessions");
        }
    }
}
