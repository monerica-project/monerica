using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DirectoryManager.Data.Migrations;

/// <inheritdoc />
public partial class AddDirectoryEntryContacts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DirectoryEntryContacts",
            columns: table => new
            {
                DirectoryEntryContactId = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                DirectoryEntryId = table.Column<int>(type: "integer", nullable: false),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                ContactType = table.Column<int>(type: "integer", nullable: false),
                Value = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                Label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CreatedByUserId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                UpdatedByUserId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DirectoryEntryContacts", x => x.DirectoryEntryContactId);
                table.ForeignKey(
                    name: "FK_DirectoryEntryContacts_DirectoryEntries_DirectoryEntryId",
                    column: x => x.DirectoryEntryId,
                    principalTable: "DirectoryEntries",
                    principalColumn: "DirectoryEntryId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DirectoryEntryContacts_DirectoryEntryId_SortOrder",
            table: "DirectoryEntryContacts",
            columns: new[] { "DirectoryEntryId", "SortOrder" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DirectoryEntryContacts");
    }
}
