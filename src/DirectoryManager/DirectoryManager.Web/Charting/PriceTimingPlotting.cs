using DirectoryManager.Web.Revenue;
using ScottPlot;

namespace DirectoryManager.Web.Charting
{
    // Server-rendered PNG charts for the admin "payments vs. price" page (the site is no-JS).
    // Two charts share one date axis: the coin's price with each payment on it, and the dollars per payment.
    public static class PriceTimingPlotting
    {
        private const string PriceHex = "#ff8c1a";      // daily price line
        private const string FullPriceHex = "#22d3ff";  // payment at full price
        private const string DiscountHex = "#ff4dd2";   // payment with a discount / the discount itself
        private const int Width = 1400;
        private const int PriceHeight = 620;

        // The same plot-area edges on both charts, so their date axes line up when stacked.
        private static readonly PixelPadding Padding = new(95, 30, 55, 50);

        /// <summary>The coin's daily price as a line, with one dot per payment at the rate it was paid at (bigger dot = more dollars).</summary>
        public static byte[] PriceWithPayments(PriceTimingResult data, string coin, DateTime startUtc, DateTime endUtc)
        {
            var plt = new Plot();
            var rows = data.Rows.Where(r => r.RateWhenPaid is > 0m).ToList();

            if (data.Prices.Count == 0 && rows.Count == 0)
            {
                plt.Title("No payments or price history in this period");
                return plt.GetDarkImageBytes(Width, 620, ImageFormat.Png);
            }

            if (data.Prices.Count > 0)
            {
                var line = plt.Add.Scatter(
                    data.Prices.Select(p => p.Day.ToOADate()).ToArray(),
                    data.Prices.Select(p => (double)p.Usd).ToArray());
                line.MarkerSize = 0;
                line.LineWidth = 2;
                line.Color = Color.FromHex(PriceHex);
                line.LegendText = $"{coin} price (daily)";
            }

            if (data.CurrentRate is > 0m)
            {
                var now = plt.Add.HorizontalLine((double)data.CurrentRate.Value);
                now.Color = Color.FromHex(ChartColors.DarkNowHex);
                now.LineWidth = 1.5f;
                now.LinePattern = LinePattern.Dashed;
                now.LegendText = $"Rate now ({data.CurrentRate.Value:N2})";
            }

            // Dot area grows with the dollars paid, so the big payments stand out.
            var maxUsd = rows.Count > 0 ? (double)rows.Max(r => r.UsdPaid) : 0d;
            bool anyFull = false, anyDiscounted = false;
            var dots = new List<(PriceTimingRow Row, float Size)>();
            foreach (var r in rows.OrderByDescending(r => r.UsdPaid))
            {
                var discounted = r.DiscountUsd > 0m;
                var size = maxUsd > 0d ? 9f + (26f * (float)Math.Sqrt((double)r.UsdPaid / maxUsd)) : 12f;
                plt.Add.Marker(
                    r.PaidUtc.ToOADate(),
                    (double)r.RateWhenPaid!.Value,
                    MarkerShape.FilledCircle,
                    size,
                    Color.FromHex(discounted ? DiscountHex : FullPriceHex).WithAlpha(0.78));
                dots.Add((r, size));

                anyDiscounted |= discounted;
                anyFull |= !discounted;
            }

            // Legend dots at one fixed size (the real dots vary with the dollars paid).
            if (anyFull)
            {
                plt.Legend.ManualItems.Add(LegendDot("Payment at full price", FullPriceHex));
            }

            if (anyDiscounted)
            {
                plt.Legend.ManualItems.Add(LegendDot("Payment with a discount", DiscountHex));
            }

            plt.Axes.DateTimeTicksBottom();
            SetDateLimits(plt, startUtc, endUtc);
            // Headroom above the data for the legend row, so it never covers a price spike.
            plt.Axes.Margins(bottom: 0.08, top: 0.22);
            plt.Title($"{coin} price and each payment (dot = rate paid; bar underneath = dollars paid)");
            plt.YLabel($"USD per 1 {coin}");
            plt.Legend.Orientation = Orientation.Horizontal;
            plt.ShowLegend(Alignment.UpperLeft);
            plt.Layout.Fixed(Padding);

            // Settle the axis limits now, then open a strip under the prices for the payment bars.
            plt.Axes.AutoScale();
            SetDateLimits(plt, startUtc, endUtc);
            AddPaymentBars(plt, dots, startUtc, endUtc);

            return plt.GetDarkImageBytes(Width, PriceHeight, ImageFormat.Png);
        }

        // Like the volume bars on a stock chart: under each dot, a bar rising from the bottom of the
        // chart whose height is the dollars paid, relative to the biggest payment shown. The bars get
        // their own strip below the prices; the amount is written on top of a bar where it fits.
        private static void AddPaymentBars(Plot plt, List<(PriceTimingRow Row, float Size)> dots, DateTime startUtc, DateTime endUtc)
        {
            if (dots.Count == 0)
            {
                return;
            }

            const double stripShare = 0.26;   // of the whole plot height
            const double tallestShare = 0.20; // the biggest payment's bar
            var prices = plt.Axes.GetLimits();
            double bottom = prices.Bottom - (prices.VerticalSpan * stripShare / (1d - stripShare));
            double span = prices.Top - bottom;
            plt.Axes.SetLimitsY(bottom, prices.Top);
            var limits = plt.Axes.GetLimits();

            double maxUsd = (double)dots.Max(d => d.Row.UsdPaid);
            double days = Math.Max(1d, endUtc.ToOADate() - startUtc.ToOADate());
            double barWidth = Math.Max(0.5, days / 160d);

            var bars = new List<Bar>();
            foreach (var (row, _) in dots)
            {
                bars.Add(new Bar
                {
                    Position = row.PaidUtc.ToOADate(),
                    ValueBase = bottom,
                    Value = bottom + (maxUsd > 0d ? (double)row.UsdPaid / maxUsd * span * tallestShare : 0d),
                    Size = barWidth,
                    FillColor = Color.FromHex(row.DiscountUsd > 0m ? DiscountHex : FullPriceHex),
                    LineWidth = 0,
                });
            }

            plt.Add.Bars(bars);
            plt.Legend.ManualItems.Add(new LegendItem
            {
                LabelText = $"Bars: dollars paid (tallest = {AmountLabel((decimal)maxUsd)})",
                FillColor = Color.FromHex(FullPriceHex),
                LineWidth = 0,
            });

            // Price ticks only beside the price area: the bar strip has no scale of its own
            // (bars are sized against the biggest payment), so numbers there would mislead.
            double rawStep = prices.VerticalSpan / 8d;
            double magnitude = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(rawStep, 1e-9))));
            double step = new[] { 1d, 2d, 5d, 10d }.Select(m => m * magnitude).First(s => s >= rawStep);
            var ticks = new List<Tick>();
            for (double v = Math.Ceiling(prices.Bottom / step) * step; v <= prices.Top; v += step)
            {
                ticks.Add(new Tick(v, v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)));
            }

            plt.Axes.Left.TickGenerator = new ScottPlot.TickGenerators.NumericManual(ticks.ToArray());

            // A faint line where the price area ends and the bar strip begins.
            var divider = plt.Add.HorizontalLine(prices.Bottom);
            divider.Color = Color.FromHex(ChartTheme.GridHex);
            divider.LineWidth = 1;

            // Amounts on top of the bars, biggest payments first; a label that would sit on another
            // one moves up a line or two, and is left out when there is still no room.
            const float fontSize = 11f, lineHeight = 13f, charWidth = 6.4f;
            double plotW = Width - Padding.Left - Padding.Right;
            double plotH = PriceHeight - Padding.Top - Padding.Bottom;
            var taken = new List<(double L, double T, double R, double B)>();
            foreach (var (row, _) in dots)
            {
                var text = AmountLabel(row.UsdPaid);
                double x = row.PaidUtc.ToOADate();
                double y = bottom + ((double)row.UsdPaid / maxUsd * span * tallestShare);
                double px = Padding.Left + ((x - limits.Left) / limits.HorizontalSpan * plotW);
                double py = Padding.Top + ((limits.Top - y) / limits.VerticalSpan * plotH);
                double half = (text.Length * charWidth / 2d) + 1d;

                foreach (var lift in new[] { 2f, 2f + lineHeight, 2f + (2 * lineHeight) })
                {
                    var box = (L: px - half, T: py - lift - lineHeight, R: px + half, B: py - lift);
                    if (taken.Any(o => box.L < o.R && box.R > o.L && box.T < o.B && box.B > o.T))
                    {
                        continue;
                    }

                    taken.Add(box);
                    var label = plt.Add.Text(text, x, y);
                    label.LabelAlignment = Alignment.LowerCenter;
                    label.LabelOffsetY = -lift;
                    label.LabelFontSize = fontSize;
                    label.LabelFontColor = Color.FromHex(ChartTheme.InkHex);
                    break;
                }
            }
        }

        // The same date range on both charts, with a little room at each end so edge dots and labels fit.
        private static void SetDateLimits(Plot plt, DateTime startUtc, DateTime endUtc)
        {
            double from = startUtc.ToOADate(), to = endUtc.ToOADate();
            double pad = Math.Max(1d, (to - from) * 0.025);
            plt.Axes.SetLimitsX(from - pad, to + pad);
        }

        // Short dollar amount for a dot's label: $405, $8.3k, $22k.
        private static string AmountLabel(decimal usd)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (usd >= 10000m)
            {
                return "$" + (usd / 1000m).ToString("0", inv) + "k";
            }

            return usd >= 1000m ? "$" + (usd / 1000m).ToString("0.#", inv) + "k" : "$" + usd.ToString("0", inv);
        }

        private static LegendItem LegendDot(string label, string hex) => new()
        {
            LabelText = label,
            MarkerShape = MarkerShape.FilledCircle,
            MarkerSize = 11,
            MarkerFillColor = Color.FromHex(hex),
            MarkerLineColor = Color.FromHex(hex),
            LineWidth = 0,
        };

        /// <summary>One bar per payment on the same date axis: dollars paid, with any discount stacked on top.</summary>
        public static byte[] PaymentAmounts(PriceTimingResult data, DateTime startUtc, DateTime endUtc)
        {
            var plt = new Plot();
            if (data.Rows.Count == 0)
            {
                plt.Title("No payments in this period");
                return plt.GetDarkImageBytes(Width, 420, ImageFormat.Png);
            }

            var span = Math.Max(1d, endUtc.ToOADate() - startUtc.ToOADate());
            var barWidth = Math.Max(0.6, span / 140d);

            var paid = new List<Bar>();
            var discounts = new List<Bar>();
            foreach (var r in data.Rows)
            {
                var x = r.PaidUtc.ToOADate();
                paid.Add(new Bar
                {
                    Position = x,
                    Value = (double)r.UsdPaid,
                    Size = barWidth,
                    FillColor = Color.FromHex(FullPriceHex),
                    LineWidth = 0,
                });

                if (r.DiscountUsd > 0m)
                {
                    discounts.Add(new Bar
                    {
                        Position = x,
                        ValueBase = (double)r.UsdPaid,
                        Value = (double)r.ListPriceUsd,
                        Size = barWidth,
                        FillColor = Color.FromHex(DiscountHex),
                        LineWidth = 0,
                    });
                }
            }

            plt.Add.Bars(paid).LegendText = "USD paid";
            if (discounts.Count > 0)
            {
                plt.Add.Bars(discounts).LegendText = "Discount given";
            }

            plt.Axes.DateTimeTicksBottom();
            SetDateLimits(plt, startUtc, endUtc);
            plt.Axes.Margins(bottom: 0, top: 0.25);
            plt.Title("Dollars per payment (same dates as the chart above)");
            plt.YLabel("USD");
            plt.Legend.Orientation = Orientation.Horizontal;
            plt.ShowLegend(Alignment.UpperLeft);
            plt.Layout.Fixed(Padding);
            return plt.GetDarkImageBytes(Width, 420, ImageFormat.Png);
        }
    }
}
