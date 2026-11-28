using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DirectoryManager.Data.Migrations;

/// <inheritdoc />
public partial class AddReviewAutoApprove : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "AiOrderAutoApprove",
            table: "DirectoryEntryReviews",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTime>(
            name: "AutoApprovedUtc",
            table: "DirectoryEntryReviews",
            type: "timestamp with time zone",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "AiOrderAutoApprove",
            table: "DirectoryEntryReviews");

        migrationBuilder.DropColumn(
            name: "AutoApprovedUtc",
            table: "DirectoryEntryReviews");
    }
}
