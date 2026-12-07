namespace Crystalforge.Gameplay.Economy
{
    /// <summary>
    /// Identifies the source or reason category for a Coins wallet transaction.
    /// </summary>
    public enum CoinSource
    {
        StartingCoins = 0,
        EnemyKill = 1,
        WaveClear = 2,
        Spend = 3,
        ManualOrTest = 4
    }

    /// <summary>
    /// Immutable record describing a single atomic Coins balance change.
    /// </summary>
    public readonly struct CoinTransaction
    {
        public readonly int Delta;
        public readonly int PreviousBalance;
        public readonly int NewBalance;
        public readonly CoinSource Source;
        public readonly string Reason;

        public CoinTransaction(int delta, int previousBalance, int newBalance, CoinSource source, string reason)
        {
            Delta = delta;
            PreviousBalance = previousBalance;
            NewBalance = newBalance;
            Source = source;
            Reason = reason ?? string.Empty;
        }
    }
}
