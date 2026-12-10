using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DirectoryManager.Data.Migrations;

/// <inheritdoc />
public partial class AddWalletTransactions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WalletTransactions",
            columns: table => new
            {
                WalletTransactionId = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                TxId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Direction = table.Column<int>(type: "integer", nullable: false),
                SubaddrAccount = table.Column<int>(type: "integer", nullable: false),
                AmountXmr = table.Column<decimal>(type: "numeric(24,12)", nullable: false),
                FeeXmr = table.Column<decimal>(type: "numeric(24,12)", nullable: true),
                BlockHeight = table.Column<long>(type: "bigint", nullable: false),
                OccurredUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Label = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                PaymentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                ExcludedFromRevenue = table.Column<bool>(type: "boolean", nullable: false),
                ImportedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ImportFileName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WalletTransactions", x => x.WalletTransactionId);
            });

        migrationBuilder.CreateIndex(
            name: "IX_WalletTransactions_OccurredUtc",
            table: "WalletTransactions",
            column: "OccurredUtc");

        migrationBuilder.CreateIndex(
            name: "IX_WalletTransactions_TxId_Direction_Account",
            table: "WalletTransactions",
            columns: new[] { "TxId", "Direction", "SubaddrAccount" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "WalletTransactions");
    }
}
