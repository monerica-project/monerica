using System.Globalization;
using BtcPayServer.API.Models;

namespace DirectoryManager.Web.Helpers
{
    public sealed record LatePaymentCheck(LatePaymentState State, decimal SettledXmr, DateTime? LastReceivedUtc, double MinutesLate);
}
