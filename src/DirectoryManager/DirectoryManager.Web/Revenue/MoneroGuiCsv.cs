using System.Globalization;
using System.Text;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;

namespace DirectoryManager.Web.Revenue
{
    /// <summary>
    /// Reads the transaction history CSV that the Monero GUI wallet exports (History, Export).
    /// Its header is: blockHeight,epoch,date,direction,amount,atomicAmount,fee,txid,label,
    /// subaddrAccount,paymentId,description. Columns are found by name, so a reordered or
    /// shortened export still works as long as it has a transaction id, a direction, an amount
    /// and a time (epoch or date).
    /// </summary>
    public static class MoneroGuiCsv
    {
        public const int MaxRows = 200_000;
        private const decimal AtomicPerXmr = 1_000_000_000_000m;

        public sealed class Result
        {
            public List<WalletTransaction> Rows { get; } = new();

            public List<string> Errors { get; } = new();

            /// <summary>Lines skipped as unusable (reported in <see cref="Errors"/>, up to a limit).</summary>
            public int Skipped { get; set; }
        }

        public static Result Parse(TextReader reader, string? fileName = null)
        {
            var result = new Result();
            var header = ReadRecord(reader);
            if (header is null)
            {
                result.Errors.Add("The file is empty.");
                return result;
            }

            var col = header
                .Select((name, i) => (Name: name.Trim().TrimStart('﻿').ToLowerInvariant(), Index: i))
                .GroupBy(x => x.Name)
                .ToDictionary(g => g.Key, g => g.First().Index);

            int Col(string name) => col.TryGetValue(name.ToLowerInvariant(), out var i) ? i : -1;
            int cTx = Col("txid"), cDir = Col("direction"), cAmount = Col("amount"), cAtomic = Col("atomicAmount"),
                cEpoch = Col("epoch"), cDate = Col("date"), cHeight = Col("blockHeight"), cFee = Col("fee"),
                cLabel = Col("label"), cAccount = Col("subaddrAccount"), cPid = Col("paymentId"), cDesc = Col("description");

            if (cTx < 0 || cDir < 0 || (cAmount < 0 && cAtomic < 0) || (cEpoch < 0 && cDate < 0))
            {
                result.Errors.Add("This does not look like a Monero GUI history export: it needs the columns txid, direction, amount (or atomicAmount) and epoch (or date).");
                return result;
            }

            int line = 1;
            List<string>? f;
            while ((f = ReadRecord(reader)) != null)
            {
                line++;
                if (f.Count == 1 && string.IsNullOrWhiteSpace(f[0]))
                {
                    continue;
                }

                if (result.Rows.Count >= MaxRows)
                {
                    result.Errors.Add($"Stopped after {MaxRows:N0} rows.");
                    break;
                }

                string Get(int i) => i >= 0 && i < f.Count ? f[i].Trim() : string.Empty;

                var problem = TryRow(Get, cTx, cDir, cAmount, cAtomic, cEpoch, cDate, cHeight, cFee, cLabel, cAccount, cPid, cDesc, fileName, out var row);
                if (problem != null)
                {
                    result.Skipped++;
                    if (result.Errors.Count < 20)
                    {
                        result.Errors.Add($"Line {line}: {problem}");
                    }

                    continue;
                }

                result.Rows.Add(row!);
            }

            return result;
        }

        private static string? TryRow(
            Func<int, string> get, int cTx, int cDir, int cAmount, int cAtomic, int cEpoch, int cDate, int cHeight,
            int cFee, int cLabel, int cAccount, int cPid, int cDesc, string? fileName, out WalletTransaction? row)
        {
            row = null;
            var txId = get(cTx);
            if (txId.Length != 64 || !txId.All(Uri.IsHexDigit))
            {
                return "no valid transaction id.";
            }

            var dir = get(cDir).ToLowerInvariant() switch
            {
                "in" => WalletTxDirection.In,
                "out" => WalletTxDirection.Out,
                _ => WalletTxDirection.Unknown,
            };
            if (dir == WalletTxDirection.Unknown)
            {
                return "direction is not \"in\" or \"out\".";
            }

            decimal amount;
            if (ulong.TryParse(get(cAtomic), NumberStyles.None, CultureInfo.InvariantCulture, out var atomic))
            {
                amount = atomic / AtomicPerXmr;
            }
            else if (!decimal.TryParse(get(cAmount), NumberStyles.Float, CultureInfo.InvariantCulture, out amount))
            {
                return "no readable amount.";
            }

            amount = Math.Abs(amount);

            DateTime when;
            if (long.TryParse(get(cEpoch), NumberStyles.Integer, CultureInfo.InvariantCulture, out var epoch) && epoch > 0)
            {
                when = DateTimeOffset.FromUnixTimeSeconds(epoch).UtcDateTime;
            }
            else if (DateTime.TryParse(get(cDate), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            {
                when = DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
            }
            else
            {
                return "no readable date.";
            }

            decimal? fee = decimal.TryParse(get(cFee), NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? Math.Abs(f) : null;
            long.TryParse(get(cHeight), NumberStyles.Integer, CultureInfo.InvariantCulture, out var height);
            int.TryParse(get(cAccount), NumberStyles.Integer, CultureInfo.InvariantCulture, out var account);
            var pid = get(cPid);
            if (pid.Trim('0').Length == 0)
            {
                pid = string.Empty;
            }

            row = new WalletTransaction
            {
                TxId = txId.ToLowerInvariant(),
                Direction = dir,
                SubaddrAccount = Math.Max(0, account),
                AmountXmr = amount,
                FeeXmr = fee,
                BlockHeight = Math.Max(0, height),
                OccurredUtc = when,
                Label = Clip(get(cLabel), 500),
                PaymentId = Clip(pid, 64),
                Description = Clip(get(cDesc), 1000),
                ImportFileName = Clip(fileName, 200),
            };
            return null;
        }

        private static string? Clip(string? s, int max) =>
            string.IsNullOrWhiteSpace(s) ? null : (s.Length <= max ? s : s[..max]);

        // One CSV record (RFC 4180 quoting: fields in double quotes may hold commas, newlines and "" for a quote).
        private static List<string>? ReadRecord(TextReader reader)
        {
            int c = reader.Read();
            if (c == -1)
            {
                return null;
            }

            var fields = new List<string>();
            var sb = new StringBuilder();
            bool quoted = false;
            while (c != -1)
            {
                char ch = (char)c;
                if (quoted)
                {
                    if (ch == '"')
                    {
                        if (reader.Peek() == '"')
                        {
                            sb.Append('"');
                            reader.Read();
                        }
                        else
                        {
                            quoted = false;
                        }
                    }
                    else
                    {
                        sb.Append(ch);
                    }
                }
                else if (ch == '"')
                {
                    quoted = true;
                }
                else if (ch == ',')
                {
                    fields.Add(sb.ToString());
                    sb.Clear();
                }
                else if (ch == '\n')
                {
                    break;
                }
                else if (ch != '\r')
                {
                    sb.Append(ch);
                }

                c = reader.Read();
            }

            fields.Add(sb.ToString());
            return fields;
        }
    }
}
