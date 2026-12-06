using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DirectoryManager.Data.Migrations;

/// <inheritdoc />
public partial class AddCloudflareCheck : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "Cloudflare",
            table: "DirectoryEntriesAudit",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "Cloudflare",
            table: "DirectoryEntries",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTime>(
            name: "CloudflareCheckedUtc",
            table: "DirectoryEntries",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "CloudflareCheckLogs",
            columns: table => new
            {
                CloudflareCheckLogId = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                DirectoryEntryId = table.Column<int>(type: "integer", nullable: false),
                CheckedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Host = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                Previous = table.Column<int>(type: "integer", nullable: false),
                Result = table.Column<int>(type: "integer", nullable: false),
                Changed = table.Column<bool>(type: "boolean", nullable: false),
                Evidence = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CloudflareCheckLogs", x => x.CloudflareCheckLogId);
            });

        migrationBuilder.CreateIndex(
            name: "IX_CloudflareCheckLogs_CheckedUtc",
            table: "CloudflareCheckLogs",
            column: "CheckedUtc");

        migrationBuilder.CreateIndex(
            name: "IX_CloudflareCheckLogs_DirectoryEntryId_CheckedUtc",
            table: "CloudflareCheckLogs",
            columns: new[] { "DirectoryEntryId", "CheckedUtc" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "CloudflareCheckLogs");

        migrationBuilder.DropColumn(
            name: "Cloudflare",
            table: "DirectoryEntriesAudit");

        migrationBuilder.DropColumn(
            name: "Cloudflare",
            table: "DirectoryEntries");

        migrationBuilder.DropColumn(
            name: "CloudflareCheckedUtc",
            table: "DirectoryEntries");
    }
}
