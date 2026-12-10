using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Web.Revenue;
using Xunit;

namespace DirectoryManager.Web.Tests.Revenue
{
    public class WalletImportTests
    {
        private const string Tx1 = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string Tx2 = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        private const string Tx3 = "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc";

        // Exactly the layout Monero GUI writes (TransactionHistory::writeCSV).
        private static readonly string GuiExport =
            "blockHeight,epoch,date,direction,amount,atomicAmount,fee,txid,label,subaddrAccount,paymentId,description\n" +
            $"3301234,1764979200,2025-12-06 00:00,in,1.5,1500000000000,,{Tx1},\"Sponsor, main\",0,,\"paid \"\"main\"\" slot\"\n" +
            $"3301300,1765065600,2025-12-07 00:00,out,0.25,250000000000,0.0000312,{Tx2},\"\",0,,\"\"\n" +
            $"0,1767225600,2026-01-01 00:00,in,0.000000000001,1,,{Tx3},\"\",0,0000000000000000,\"\"\n";

        [Fact]
        public void Parses_The_Gui_Export()
        {
            var r = MoneroGuiCsv.Parse(new StringReader(GuiExport), "monero-txs_1.csv");

            Assert.Empty(r.Errors);
            Assert.Equal(3, r.Rows.Count);

            var first = r.Rows[0];
            Assert.Equal(Tx1, first.TxId);
            Assert.Equal(WalletTxDirection.In, first.Direction);
            Assert.Equal(1.5m, first.AmountXmr);
            Assert.Equal(new DateTime(2025, 12, 6, 0, 0, 0, DateTimeKind.Utc), first.OccurredUtc);
            Assert.Equal(DateTimeKind.Utc, first.OccurredUtc.Kind);
            Assert.Equal("Sponsor, main", first.Label);
            Assert.Equal("paid \"main\" slot", first.Description);
            Assert.Equal(3301234, first.BlockHeight);
            Assert.Equal("monero-txs_1.csv", first.ImportFileName);

            Assert.Equal(WalletTxDirection.Out, r.Rows[1].Direction);
            Assert.Equal(0.0000312m, r.Rows[1].FeeXmr);

            // Atomic units are exact: 1 piconero, and an all-zero payment id is dropped.
            Assert.Equal(0.000000000001m, r.Rows[2].AmountXmr);
            Assert.Null(r.Rows[2].PaymentId);
            Assert.Equal(0, r.Rows[2].BlockHeight);
        }

        [Fact]
        public void Handles_Windows_Line_Endings_And_A_Byte_Order_Mark()
        {
            var r = MoneroGuiCsv.Parse(new StringReader("﻿" + GuiExport.Replace("\n", "\r\n")));
            Assert.Empty(r.Errors);
            Assert.Equal(3, r.Rows.Count);
        }

        [Fact]
        public void Rejects_A_File_That_Is_Not_A_Wallet_Export()
        {
            var r = MoneroGuiCsv.Parse(new StringReader("name,email\nbob,bob@example.com\n"));
            Assert.Empty(r.Rows);
            Assert.NotEmpty(r.Errors);
        }

        [Fact]
        public void Skips_Bad_Lines_And_Keeps_The_Rest()
        {
            var csv = "blockHeight,epoch,date,direction,amount,atomicAmount,fee,txid,label,subaddrAccount,paymentId,description\n" +
                      "1,1764979200,x,in,1,1000000000000,,nothex,\"\",0,,\"\"\n" +
                      $"1,1764979200,x,sideways,1,1000000000000,,{Tx1},\"\",0,,\"\"\n" +
                      $"1,1764979200,x,in,2,2000000000000,,{Tx2},\"\",0,,\"\"\n";
            var r = MoneroGuiCsv.Parse(new StringReader(csv));
            Assert.Single(r.Rows);
            Assert.Equal(2, r.Skipped);
            Assert.Equal(2m, r.Rows[0].AmountXmr);
        }

        [Fact]
        public void Summary_Counts_Only_Incoming_Not_Excluded()
        {
            var rows = new List<WalletTransaction>
            {
                In(Tx1, 1.5m, new DateTime(2025, 12, 6, 0, 0, 0, DateTimeKind.Utc), usd: 300m),
                In(Tx3, 2m, new DateTime(2026, 2, 3, 0, 0, 0, DateTimeKind.Utc)),
                In("dd", 5m, new DateTime(2026, 2, 4, 0, 0, 0, DateTimeKind.Utc), excluded: true, usd: 999m),
                new() { TxId = Tx2, Direction = WalletTxDirection.Out, AmountXmr = 0.25m, OccurredUtc = new DateTime(2025, 12, 7, 0, 0, 0, DateTimeKind.Utc) },
            };

            var s = WalletRevenueSummary.Build(rows);

            Assert.Equal(3.5m, s.TotalReceivedXmr);
            Assert.Equal(300m, s.TotalReceivedUsd);
            Assert.Equal(2, s.IncomingCount);
            Assert.Equal(1, s.UnpricedCount);
            Assert.Equal(5m, s.ExcludedXmr);
            Assert.Equal(0.25m, s.TotalSentXmr);

            // Dec, Jan (empty), Feb, newest first.
            Assert.Equal(3, s.Months.Count);
            Assert.Equal(new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), s.Months[0].Start);
            Assert.Equal(1, s.Months[0].Unpriced);
            Assert.Equal(0m, s.Months[1].ReceivedXmr);
            Assert.Equal(300m, s.Months[2].ReceivedUsd);

            Assert.Equal(new[] { 2026, 2025 }, s.Years.Select(y => y.Start.Year));
        }

        [Fact]
        public void Price_Uses_The_Same_Day_Then_The_Closest_Day()
        {
            static DateTime D(int m, int d) => new(2025, m, d, 0, 0, 0, DateTimeKind.Utc);
            var prices = new Dictionary<DateTime, decimal> { [D(3, 10)] = 200m, [D(3, 12)] = 210m, [D(3, 20)] = 250m };

            Assert.Equal((200m, "daily"), XmrDailyPrices.PriceFor(D(3, 10).AddHours(23), prices));

            // Missing day: the earlier neighbour wins a tie.
            Assert.Equal((200m, "nearby day"), XmrDailyPrices.PriceFor(D(3, 11).AddHours(5), prices));

            // More than three days from any price: none.
            Assert.Null(XmrDailyPrices.PriceFor(D(3, 16), prices));
            Assert.Null(XmrDailyPrices.PriceFor(D(1, 1), prices));
        }

        private static WalletTransaction In(string tx, decimal xmr, DateTime when, bool excluded = false, decimal? usd = null) =>
            new() { TxId = tx, Direction = WalletTxDirection.In, AmountXmr = xmr, OccurredUtc = when, ExcludedFromRevenue = excluded, AmountUsd = usd };
    }
}
