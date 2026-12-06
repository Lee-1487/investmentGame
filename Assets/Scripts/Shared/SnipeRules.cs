using System;

namespace BlackWhale.Shared
{
    /// <summary>
    /// 증강 "저격!" (공격): 실시간 매매 중 왼쪽 전광판에서 다른 플레이어 1명을 골라 쏜다.
    /// 맞은 사람은 BANK를 뺀 모든 보유 주식(매수·매도 포지션 모두)이 그 순간 공개된 종가로 강제 정리되고,
    /// 그 뒤 BlockDays일 동안 BANK 말고는 새로 사거나(매수) 늘릴 수 없다. 파는 것은 언제든 된다.
    /// 턴마다 1번 쓸 수 있다. 교환 턴에는 남의 계좌를 조종 중이라 쓸 수 없다.
    /// 누가 누구를 쐈는지는 모두에게 공개된다(전광판 연출).
    /// </summary>
    public static class SnipeRules
    {
        public const string Id = "SNIPE";
        public const string Use = "USE_SNIPE";
        public const int BlockDays = 5;

        /// <summary>이번 턴에 이 계좌가 저격할 수 있는지(전광판 클릭 가능 표시용).</summary>
        public static bool CanUse(PublicState s, PortfolioState p)
            => s != null && p != null && s.stockSystem && s.phase == Protocol.Investment && !s.swapTurn && !s.paused
               && p.augments != null && Array.IndexOf(p.augments, Id) >= 0
               && p.snipeUsedTurn != s.turn && p.processedDay < 30;

        public static bool CanTarget(PublicState s, PortfolioState p, string self, string target)
            => CanUse(s, p) && !string.IsNullOrEmpty(target) && target != self;

        /// <summary>이번 턴 공개된 저격 기록 중, 이 플레이어가 지금(processedDay) 매수 금지 중이면 남은 일수, 아니면 0.</summary>
        public static int BlockedDaysLeft(PublicState s, string player, int processedDay)
        {
            if (s?.snipes == null || string.IsNullOrEmpty(player)) return 0;
            int until = 0;
            foreach (var e in s.snipes) if (e != null && e.targetId == player && e.blockedUntilDay > until) until = e.blockedUntilDay;
            return Math.Max(0, until - processedDay);
        }
    }

    /// <summary>저격 한 번의 공개 기록. day = 쏜 시점의 공개 일차, closedShares = 강제 정리된 주식 수(BANK 제외),
    /// blockedUntilDay = 이 일차가 공개될 때부터 다시 매수할 수 있다.</summary>
    [Serializable] public sealed class SnipeEvent
    {
        public string shooterId, targetId;
        public int day, closedShares, blockedUntilDay, order;
    }

    public interface ISnipeMarket
    {
        RuleResult UseSnipe(RequestContext context, string targetPlayerId);
        /// <summary>이번 턴에 일어난 저격(쏜 순서대로).</summary>
        SnipeEvent[] SnipesThisTurn { get; }
    }
}
