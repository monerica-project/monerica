using DirectoryManager.Data.Models;

namespace DirectoryManager.Data.Repositories.Interfaces
{
    public interface IWalletTransactionRepository
    {
        /// <summary>All imported wallet transactions, newest first.</summary>
        Task<List<WalletTransaction>> GetAllAsync(CancellationToken ct = default);

        /// <summary>
        /// Adds rows not seen before (same transaction id, direction and account) and fills in the
        /// block height and amounts of rows that were still pending in an earlier import.
        /// </summary>
        /// <returns>How many rows were added and how many earlier rows were updated.</returns>
        Task<(int Added, int Updated)> ImportAsync(IReadOnlyList<WalletTransaction> rows, CancellationToken ct = default);

        /// <summary>Incoming transactions that have no USD value yet.</summary>
        Task<List<WalletTransaction>> GetUnpricedIncomingAsync(CancellationToken ct = default);

        /// <summary>Saves the price and USD value of one transaction.</summary>
        Task<bool> SetPriceAsync(int walletTransactionId, decimal xmrUsdPrice, string priceSource, CancellationToken ct = default);

        Task<bool> DeleteAsync(int walletTransactionId, CancellationToken ct = default);

        /// <returns>How many rows were deleted.</returns>
        Task<int> DeleteAllAsync(CancellationToken ct = default);

        Task<bool> SetExcludedAsync(int walletTransactionId, bool excluded, CancellationToken ct = default);
    }
}
