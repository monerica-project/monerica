namespace DirectoryManager.Data.Enums
{
    /// <summary>Direction of a wallet transaction, as in the Monero GUI CSV export ("in" / "out").</summary>
    public enum WalletTxDirection
    {
        Unknown = 0,
        In = 1,
        Out = 2,
    }
}
