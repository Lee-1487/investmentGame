using System;
using System.Collections.Generic;
using System.Linq;
using BlackWhale.Shared;

namespace BlackWhale.Rules
{
    /// <summary>증강 "저격!". 규칙은 Shared/SnipeRules.cs 참고.
    /// 강제 정리는 맞은 사람이 직접 전부 판 것(SetPosition 목표 0주)과 똑같이 처리한다:
    /// 지금까지의 손익·다른 증강 보너스는 확정되고, 그 기업 보유 기록은 새로 시작한다.</summary>
    public sealed partial class MarketService : ISnipeMarket
    {
        private readonly Dictionary<string, int> snipeUsedTurn = new Dictionary<string, int>();
        private readonly Dictionary<string, (int Turn, int Until)> snipeBlocks = new Dictionary<string, (int, int)>();
        private readonly List<(int Turn, SnipeEvent Event)> snipeLog = new List<(int, SnipeEvent)>();
        private int snipeSeq;

        public SnipeEvent[] SnipesThisTurn => StockEnabled
            ? snipeLog.Where(e => e.Turn == turn && turn > 0).Select(e => CopySnipe(e.Event)).ToArray()
            : Array.Empty<SnipeEvent>();

        private static SnipeEvent CopySnipe(SnipeEvent e) => new SnipeEvent { shooterId = e.shooterId, targetId = e.targetId,
            day = e.day, closedShares = e.closedShares, blockedUntilDay = e.blockedUntilDay, order = e.order };

        /// <summary>이 계좌가 지금 저격 때문에 BANK 외 매수가 막혀 있는지.</summary>
        private bool SnipeBuyBlocked(string player)
            => snipeBlocks.TryGetValue(player, out var b) && b.Turn == turn && ProcessedDay < b.Until;

        public RuleResult UseSnipe(RequestContext context, string targetPlayerId)
        {
            string error = CheckContext(context, Protocol.Investment);
            if (error != "") return new RuleResult(error);
            if (!StockEnabled || !liveTrading || allLocked || ProcessedDay >= 30) return new RuleResult("ORDER_LOCKED");
            if (SwapActive) return new RuleResult("SNIPE_SWAP");
            if (!stockPlayers.TryGetValue(context.PlayerId, out var shooter) || !shooter.Augments.Contains(SnipeRules.Id)) return new RuleResult("SNIPE_UNAVAILABLE");
            if (snipeUsedTurn.TryGetValue(context.PlayerId, out int used) && used == turn) return new RuleResult("SNIPE_USED");
            if (string.IsNullOrEmpty(targetPlayerId) || targetPlayerId == context.PlayerId || !stockPlayers.TryGetValue(targetPlayerId, out var target))
                return new RuleResult("SNIPE_INVALID_TARGET");

            int closed = 0;
            foreach (string company in InvestmentRules.CompanyIds)
            {
                if (company == "BANK") continue;
                int current = target.Shares[company];
                if (current == 0) continue;
                RealizeAugmentBonus(target, targetPlayerId, company);
                foreach (var slot in target.Slots.Where(s => s.Claim == company))
                {
                    slot.Active = false; slot.Claim = null; slot.IsShort = false;
                    slot.BoughtDay = -1; slot.EntryBps = 0; slot.Plan = Array.Empty<Interval>();
                }
                target.Shares[company] = 0;
                if (current > 0) target.AugmentSoldCompanies.Add(company);
                target.Streak[company] = 0;
                ResetAugmentHoldingSession(target, company);
                fills[company].Add(new StockFill { playerId = targetPlayerId, day = ProcessedDay, quantity = -current });
                closed += Math.Abs(current);
            }
            int until = Math.Min(31, ProcessedDay + SnipeRules.BlockDays);
            if (!snipeBlocks.TryGetValue(targetPlayerId, out var old) || old.Turn != turn || old.Until < until)
                snipeBlocks[targetPlayerId] = (turn, until);
            snipeUsedTurn[context.PlayerId] = turn;
            snipeLog.Add((turn, new SnipeEvent { shooterId = context.PlayerId, targetId = targetPlayerId, day = ProcessedDay,
                closedShares = closed, blockedUntilDay = until, order = ++snipeSeq }));
            return new RuleResult();
        }

        private void DecorateSnipePortfolio(string player, PortfolioState state)
        {
            if (snipeUsedTurn.TryGetValue(player, out int used)) state.snipeUsedTurn = used;
            if (snipeBlocks.TryGetValue(player, out var b) && b.Turn == turn && ProcessedDay < b.Until) state.buyBlockedUntilDay = b.Until;
        }

        private Action CaptureSnipeState()
        {
            var used = new Dictionary<string, int>(snipeUsedTurn);
            var blocks = new Dictionary<string, (int, int)>(snipeBlocks);
            var log = snipeLog.Select(e => (e.Turn, CopySnipe(e.Event))).ToList();
            int seq = snipeSeq;
            return () =>
            {
                snipeUsedTurn.Clear(); foreach (var v in used) snipeUsedTurn[v.Key] = v.Value;
                snipeBlocks.Clear(); foreach (var v in blocks) snipeBlocks[v.Key] = v.Value;
                snipeLog.Clear(); snipeLog.AddRange(log.Select(e => (e.Item1, CopySnipe(e.Item2))));
                snipeSeq = seq;
            };
        }
    }
}
