using PKHeX.Core;

namespace SysBot.Pokemon;

public class SurpriseTradeDistributor<T> where T : PKM, new()
{
    public readonly Dictionary<string, SurpriseTradeRequest<T>> SurpriseTrade;
    public readonly SurprisePool<T> Pool;

    public SurpriseTradeDistributor(SurprisePool<T> pool)
    {
        Pool = pool;
        SurpriseTrade = Pool.Files;
    }
}

