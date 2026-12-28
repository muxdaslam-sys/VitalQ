using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalQ.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddClinicalLifecycleAndFamilyOwnerColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AgingAnchorUtc",
                table: "QueueTokens",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SkipCount",
                table: "QueueTokens",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "SkippedAtUtc",
                table: "QueueTokens",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FamilyOwnerUserId",
                table: "Patients",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Patients_FamilyOwnerUserId",
                table: "Patients",
                column: "FamilyOwnerUserId",
                filter: "[FamilyOwnerUserId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Patients_Users_FamilyOwnerUserId",
                table: "Patients",
                column: "FamilyOwnerUserId",
                principalTable: "Users",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Patients_Users_FamilyOwnerUserId",
                table: "Patients");

            migrationBuilder.DropIndex(
                name: "IX_Patients_FamilyOwnerUserId",
                table: "Patients");

            migrationBuilder.DropColumn(
                name: "AgingAnchorUtc",
                table: "QueueTokens");

            migrationBuilder.DropColumn(
                name: "SkipCount",
                table: "QueueTokens");

            migrationBuilder.DropColumn(
                name: "SkippedAtUtc",
                table: "QueueTokens");

            migrationBuilder.DropColumn(
                name: "FamilyOwnerUserId",
                table: "Patients");
        }
    }
}
