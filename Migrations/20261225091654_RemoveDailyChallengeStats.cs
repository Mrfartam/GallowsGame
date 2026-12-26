using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GallowsGame.Migrations
{
    /// <inheritdoc />
    public partial class RemoveDailyChallengeStats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NumberOfParticipants",
                table: "Challenges");

            migrationBuilder.DropColumn(
                name: "WinRate",
                table: "Challenges");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "NumberOfParticipants",
                table: "Challenges",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<float>(
                name: "WinRate",
                table: "Challenges",
                type: "real",
                nullable: false,
                defaultValue: 0f);
        }
    }
}
