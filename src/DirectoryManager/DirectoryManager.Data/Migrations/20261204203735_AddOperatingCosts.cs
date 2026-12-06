using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DirectoryManager.Data.Migrations;

/// <inheritdoc />
public partial class AddOperatingCosts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "OperatingCosts",
            columns: table => new
            {
                OperatingCostId = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PaidDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Category = table.Column<int>(type: "integer", nullable: false),
                Vendor = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                Description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                UsdAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                PaidWith = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                Frequency = table.Column<int>(type: "integer", nullable: false),
                Reference = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CreatedByUserId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                UpdatedByUserId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OperatingCosts", x => x.OperatingCostId);
            });

        migrationBuilder.CreateIndex(
            name: "IX_OperatingCosts_Category_PaidDate",
            table: "OperatingCosts",
            columns: new[] { "Category", "PaidDate" });

        migrationBuilder.CreateIndex(
            name: "IX_OperatingCosts_PaidDate",
            table: "OperatingCosts",
            column: "PaidDate");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "OperatingCosts");
    }
}
