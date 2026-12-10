using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DirectoryManager.Data.Migrations;

/// <inheritdoc />
public partial class AddWalletTransactionPrices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "AmountUsd",
            table: "WalletTransactions",
            type: "numeric(18,2)",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PriceSource",
            table: "WalletTransactions",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "XmrUsdPrice",
            table: "WalletTransactions",
            type: "numeric(18,4)",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "AmountUsd",
            table: "WalletTransactions");

        migrationBuilder.DropColumn(
            name: "PriceSource",
            table: "WalletTransactions");

        migrationBuilder.DropColumn(
            name: "XmrUsdPrice",
            table: "WalletTransactions");
    }
}
