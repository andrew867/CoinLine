using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HostPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDlaRecoveryEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ApprovedCompatibilityRuleId",
                table: "FirmwareUpdateJobs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApprovedSourceImageSha256Hex",
                table: "FirmwareUpdateJobs",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "IncomingInterruptAfterPackets",
                table: "FirmwareUpdateJobs",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ApprovedCompatibilityRuleId",
                table: "FirmwareUpdateJobs");

            migrationBuilder.DropColumn(
                name: "ApprovedSourceImageSha256Hex",
                table: "FirmwareUpdateJobs");

            migrationBuilder.DropColumn(
                name: "IncomingInterruptAfterPackets",
                table: "FirmwareUpdateJobs");
        }
    }
}
