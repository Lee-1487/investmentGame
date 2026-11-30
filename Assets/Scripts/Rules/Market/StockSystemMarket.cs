using System;
using System.Collections.Generic;
using System.Linq;
using BlackWhale.Shared;

namespace BlackWhale.Rules
{
    public sealed partial class MarketService : IStockMarketSystem, IDeveloperCheckpoint
    {
        private sealed class Slot
        {
            public string Claim;
            public bool Active;
            public Interval[] Plan = Array.Empty<Interval>();
            /// <summary>실시간 매수: 산 시점의 완료된 날(ProcessedDay). 다음 날 봉 안에서 체결된다. -1 = 실시간 매수 아님.</summary>
            public int BoughtDay = -1;
            /// <summary>이 주식의 매수가(0일 대비 bps) = 산 날 봉의 종가(양봉이면 맨 위, 음봉이면 맨 아래). 봉이 닫힌 뒤 정해진다.</summary>
            public int EntryBps;
        }
        private readonly Dictionary<string, List<StockFill>> fills = InvestmentRules.CompanyIds.ToDictionary(id => id, id => new List<StockFill>());
        private bool liveTrading;
        public int ProcessedDay { get; private set; }
        private sealed class StockPlayer
        {
            public readonly Dictionary<string, int> Shares = InvestmentRules.CompanyIds.ToDictionary(c => c, c => 0);
            public readonly Dictionary<string, int> Streak = InvestmentRules.CompanyIds.ToDictionary(c => c, c => 0);
            public readonly List<string> Augments = new List<string>();
            public string[] Candidates = new string[0];
            public string[] CandidateDeck = Array.Empty<string>();
            public bool[] CandidateRerolled = Array.Empty<bool>();
            public int DownturnEntries;
            public readonly HashSet<string> EnteredDownturns = new HashSet<string>();
            public readonly HashSet<string> ConvertedDownturns = new HashSet<string>();
            public bool Chosen = true, PriorityUsed;
            public string Focus;
            public readonly Slot[] Slots = Enumerable.Range(0, StockRules.Slots).Select(i => new Slot()).ToArray();
            public readonly Dictionary<string, int[]> DailyQuantity = InvestmentRules.CompanyIds.ToDictionary(id => id, id => new int[31]);
            public readonly Dictionary<string, decimal> Gain = InvestmentRules.CompanyIds.ToDictionary(id => id, id => 0m);
            // New augment progress is tracked per continuous holding session. A full sell starts a new session.
            public readonly Dictionary<string, HashSet<int>> AugmentBuyDays = InvestmentRules.CompanyIds.ToDictionary(id => id, id => new HashSet<int>());
            public readonly Dictionary<string, int> AugmentHeldDays = InvestmentRules.CompanyIds.ToDictionary(id => id, id => 0);
            public readonly HashSet<string> AugmentSoldCompanies = new HashSet<string>();
            public readonly Dictionary<string, long> RealizedAugmentBonus = InvestmentRules.CompanyIds.ToDictionary(id => id, id => 0L);
            public Interval[] BankPlan = Array.Empty<Interval>();
            public int Discount, OpportunityTurn, PendingDiscount;
            public int DraftSharesRemaining = StockRules.SharesPerPick;
        }
        private readonly Dictionary<string, StockPlayer> stockPlayers = new Dictionary<string, StockPlayer>();
        private readonly Dictionary<int, Dictionary<string, Dictionary<string, int>>> stockHistory = new Dictionary<int, Dictionary<string, Dictionary<string, int>>>();
        private int stockSeed;
        private static StockPlayer CopyStockPlayer(StockPlayer original)
        {
            var copy = new StockPlayer { Chosen = original.Chosen, PriorityUsed = original.PriorityUsed, Focus = original.Focus,
                Candidates = (string[])original.Candidates.Clone(), BankPlan = Copy(original.BankPlan),
                Discount = original.Discount, OpportunityTurn = original.OpportunityTurn, PendingDiscount = original.PendingDiscount,
                DraftSharesRemaining = original.DraftSharesRemaining };
            copy.Augments.AddRange(original.Augments);
            copy.CandidateDeck = (string[])original.CandidateDeck.Clone();
            copy.CandidateRerolled = (bool[])original.CandidateRerolled.Clone();
            copy.DownturnEntries = original.DownturnEntries;
            copy.EnteredDownturns.UnionWith(original.EnteredDownturns);
            copy.ConvertedDownturns.UnionWith(original.ConvertedDownturns);
            foreach (var company in InvestmentRules.CompanyIds) {
                copy.Shares[company] = original.Shares[company]; copy.Streak[company] = original.Streak[company];
                copy.Gain[company] = original.Gain[company]; copy.DailyQuantity[company] = (int[])original.DailyQuantity[company].Clone();
                copy.AugmentBuyDays[company] = new HashSet<int>(original.AugmentBuyDays[company]);
                copy.AugmentHeldDays[company] = original.AugmentHeldDays[company];
                copy.RealizedAugmentBonus[company] = original.RealizedAugmentBonus[company];
            }
            copy.AugmentSoldCompanies.UnionWith(original.AugmentSoldCompanies);
            for (int i = 0; i < original.Slots.Length; i++) {
                copy.Slots[i].Claim = original.Slots[i].Claim; copy.Slots[i].Active = original.Slots[i].Active;
                copy.Slots[i].Plan = Copy(original.Slots[i].Plan);
                copy.Slots[i].BoughtDay = original.Slots[i].BoughtDay; copy.Slots[i].EntryBps = original.Slots[i].EntryBps;
            }
            return copy;
        }
        private static Interval[] Copy(Interval[] values) => values.Select(i => new Interval { entryDay = i.entryDay, exitDay = i.exitDay }).ToArray();
        public Action CaptureDeveloperCheckpoint(string roomId)
        {
            int savedDay = ProcessedDay; bool savedLive = liveTrading, savedLocked = allLocked;
            var restore = new[] {
                DeveloperCheckpoint.Map(stockPlayers, CopyStockPlayer),
                DeveloperCheckpoint.Map(fills, values => new List<StockFill>(values)),
                DeveloperCheckpoint.Map(orders, Copy), DeveloperCheckpoint.Map(reservations, Copy),
                DeveloperCheckpoint.Map(selected, values => new List<string>(values)),
                DeveloperCheckpoint.Map(assets, value => value), DeveloperCheckpoint.Map(turnStartAssets, value => value),
                DeveloperCheckpoint.Map(costs, value => value), DeveloperCheckpoint.Map(costRequests, value => value),
                DeveloperCheckpoint.Map(lastTurnReturn, value => value), DeveloperCheckpoint.Map(bestTurnReturn, value => value),
                DeveloperCheckpoint.Map(history, values => values.Select(v => new ReturnPoint { turn = v.turn, returnBps = v.returnBps }).ToList()),
                DeveloperCheckpoint.Map(settledBoards, CopyBoard),
                DeveloperCheckpoint.Map(settledPlayers, values => values.Select(p => new PlayerSettlement { playerId = p.playerId,
                    startingAssets = p.startingAssets, profit = p.profit, endingAssets = p.endingAssets, turnReturnBps = p.turnReturnBps,
                    baseProfit = p.baseProfit, augmentBonus = p.augmentBonus,
                    companyProfits = p.companyProfits.Select(c => new CompanyProfit { companyId = c.companyId, allocatedAssets = c.allocatedAssets, profit = c.profit, baseProfit = c.baseProfit, augmentBonus = c.augmentBonus, returnBps = c.returnBps }).ToList() }).ToArray()),
                DeveloperCheckpoint.Map(stockReturns, values => values.ToDictionary(p => p.Key, p => p.Value.ToDictionary(c => c.Key, c => c.Value))),
                DeveloperCheckpoint.Map(stockHistory, values => values.ToDictionary(p => p.Key, p => p.Value.ToDictionary(c => c.Key, c => c.Value))),
                CaptureDrawState(), // [실험] 그리기 턴
                CaptureLeverageState() // [실험] 풀베팅
            };
            return () => { foreach (var action in restore) action(); ProcessedDay = savedDay; liveTrading = savedLive; allLocked = savedLocked; };
        }
        public bool StockEnabled { get; private set; }
        public static MarketService CreateStockSystem(int seed, StockPatternLibrary library = null)
        {
            var rules = new InvestmentRules { initialAssets = StockRules.InitialAssets, entryAtOpen = true, minHoldingDays = 1, maxHoldingDays = 30, maxIntervalsPerCompany = 0 };
            var frozenLibrary = (library ?? StockPatternLibrary.CreateDefault()).Copy();
            return new MarketService(t => GenerateStockMarket(seed, t, frozenLibrary), rules) { StockEnabled = true, stockSeed = seed, UsesWindowInformation = true };
        }
        // Pattern-only markets have no additional BIO outcome event.
        public static int BioSuccessChance(int seed, int turn) => 0;
        private static MarketData GenerateStockMarket(int seed, int turn, StockPatternLibrary library)
            => PatternMarketGenerator.Generate(seed, turn, library: library);
        private Dictionary<string, int> StockHoldings(string player)
            => stockPlayers.TryGetValue(player, out var p) ? p.Shares : new Dictionary<string, int>();
        private bool HasStockAugment(string player, string id) => stockPlayers[player].Augments.Contains(id);
        private void BeginStockTurn()
        {
            ProcessedDay = 0;
            liveTrading = false;
            ClearSwap(); // 교환 턴이면 GameRoom이 턴 시작 직후 다시 설정한다.
            ClearDrawing(); // [실험] 그리기 턴이면 GameRoom이 턴 시작 직후 다시 연다.
            foreach (var history in fills.Values) history.Clear();
            foreach (string id in players)
            {
                if (!stockPlayers.TryGetValue(id, out var p)) stockPlayers.Add(id, p = new StockPlayer());
                p.Discount = 0; p.PendingDiscount = 0;
                // The previous turn's profit is already in assets/history. Each new turn
                // starts with all thirty slots in BANK and every company supply unclaimed.
                foreach (var slot in p.Slots) { slot.Claim = null; slot.Active = false; slot.Plan = Array.Empty<Interval>(); slot.BoughtDay = -1; slot.EntryBps = 0; }
                foreach (string company in InvestmentRules.CompanyIds) {
                    p.Shares[company] = 0;
                    Array.Clear(p.DailyQuantity[company], 0, 31); p.Gain[company] = 0;
                    p.AugmentBuyDays[company].Clear(); p.AugmentHeldDays[company] = 0;
                    p.RealizedAugmentBonus[company] = 0;
                }
                p.AugmentSoldCompanies.Clear();
                p.BankPlan = Array.Empty<Interval>();
                p.DraftSharesRemaining = StockRules.SharesPerPick;
                p.Chosen = true; p.Candidates = new string[0];
                p.CandidateDeck = Array.Empty<string>(); p.CandidateRerolled = Array.Empty<bool>();
                // Counts survive turns while equipped; region keys are only needed within a turn.
                p.EnteredDownturns.Clear(); p.ConvertedDownturns.Clear();
            }
        }
        public CompanyShareState[] GetShareMarket()
            => InvestmentRules.CompanyIds.Select(id => new CompanyShareState { companyId = id,
                totalShares = id == "BANK" ? StockRules.BankSupply : StockRules.Supply,
                fills = fills[id].ToArray(), owners = players.Select(player => PublicOwner(id, player)).ToArray() }).ToArray();

        /// <summary>
        /// Calculates the current mark-to-market value without settling the turn.
        /// Every slot represents one equal fraction of the turn-start assets, matching
        /// the settlement formula. Information purchases are coins and intentionally
        /// do not reduce this value.
        /// </summary>
        public LiveAssetRow[] GetLiveAssets()
            => players.Select(player => {
                long current = EstimateStockAssets(player), start = turnStartAssets.TryGetValue(player, out var value) ? value : 0;
                return new LiveAssetRow { playerId = player, totalAssets = current, startingAssets = start, turnReturnBps = Settlement.ReturnBps(start, current) };
            }).ToArray();
        private ShareOwner PublicOwner(string company, string player)
        {
            var p = stockPlayers[player];
            if (!liveTrading && (ProcessedDay > 0 || p.Shares.Values.Any(q => q > 0)))
            {
                if (company == "BANK") return new ShareOwner { playerId = player, shares = BankSlots(p) };
                int invested = p.Slots.Count(slot => slot.Claim == company && Invested(slot, ProcessedDay));
                return new ShareOwner { playerId = player, shares = invested, reserved = p.Shares[company] - invested };
            }
            return new ShareOwner { playerId = player, shares = p.Shares[company] };
        }
        private bool Invested(Slot slot, int day) => slot.Claim != null && (slot.Plan.Length == 0 ||
            slot.Plan.Any(i => i.entryDay <= day && day <= i.exitDay));
        private int BankSlots(StockPlayer p) => p.Slots.Count(slot => !Invested(slot, ProcessedDay));
        private static int ActiveShares(StockPlayer p, string company) =>
            p.Slots.Count(s => s.Active && (s.Claim ?? "BANK") == company);

        private IEnumerable<string> AugmentCompanies(string player)
        {
            var p = stockPlayers[player];
            return InvestmentRules.CompanyIds.Where(company => company != "BANK" && p.Shares[company] > 0)
                .OrderByDescending(company => p.Shares[company]).ThenBy(company => company).Take(2);
        }

        private bool SteadyBuyReady(string player, string company)
        {
            var p = stockPlayers[player];
            return p.Augments.Contains("STEADY_BUY") && AugmentCompanies(player).Contains(company)
                && p.AugmentHeldDays[company] >= 12
                && p.AugmentBuyDays[company].Count >= 2;
        }

        private bool HoldToEndReady(string player, string company)
        {
            var p = stockPlayers[player];
            return p.Augments.Contains("HOLD_TO_END") && AugmentCompanies(player).Contains(company)
                && p.AugmentHeldDays[company] >= 25
                && ProcessedDay >= 30
                && !p.AugmentSoldCompanies.Contains(company);
        }

        private PortfolioHolding BuildHolding(string player, StockPlayer p, string company)
        {
            int heldDays = p.AugmentHeldDays[company];
            int buyDays = p.AugmentBuyDays[company].Count;
            bool steadyReady = SteadyBuyReady(player, company);
            bool holdReady = HoldToEndReady(player, company);
            long bonus = EstimateAugmentBonus(player, company);
            var entry = AverageEntry(p, company);
            return new PortfolioHolding { averageEntryBps = entry.average, entryDay = entry.firstDay, companyId = company, shares = p.Shares[company], activeShares = ActiveShares(p, company),
                consecutiveTurns = p.Streak[company], buyDays = buyDays, heldDays = heldDays,
                steadyBuyReady = steadyReady, holdToEndReady = holdReady, estimatedAugmentBonus = bonus };
        }

        public void BeginLiveTrading() { liveTrading = true; }
        public RuleResult SetPosition(RequestContext context, ShareOrder order)
        {
            string error = CheckContext(context, Protocol.Investment);
            if (error != "") return new RuleResult(error);
            if (!liveTrading || allLocked || ProcessedDay >= 30) return new RuleResult("ORDER_LOCKED");
            var p = stockPlayers[context.PlayerId];
            if (order?.companyId == null || !p.Shares.ContainsKey(order.companyId)) return new RuleResult("INVALID_COMPANY");
            string company = order.companyId;
            int target = order.targetShares;
            int delta = target - p.Shares[company];
            if (target < 0 || target > StockRules.ShareLimit(p.Augments.ToArray(), company)) return new RuleResult("SHARE_LIMIT");
            if (delta == 0) return new RuleResult();
            if (delta > StockRules.Slots - p.Shares.Values.Sum()) return new RuleResult("PORTFOLIO_FULL");
            int supply = company == "BANK" ? StockRules.BankSupply : StockRules.Supply;
            if (delta > supply - stockPlayers.Values.Sum(owner => owner.Shares[company]))
            {
                if (p.Augments.Contains("OPPORTUNITY") && p.OpportunityTurn != turn) {
                    p.OpportunityTurn = turn; p.Discount = Math.Min(4, p.Discount + 2); p.PendingDiscount = 2;
                }
                return new RuleResult("INSUFFICIENT_SHARES");
            }
            var slots = delta > 0 ? p.Slots.Where(s => s.Claim == null).Take(delta)
                : p.Slots.Where(s => s.Claim == company).Skip(target);
            foreach (var slot in slots.ToList()) {
                slot.Active = delta > 0;
                slot.Claim = slot.Active ? company : null;
                // 매수는 지금 진행 중인 봉(ProcessedDay + 1일)의 종가에 체결된다. 봉이 닫히면 SimulateDay가 확정한다.
                slot.BoughtDay = slot.Active ? ProcessedDay : -1;
                slot.EntryBps = slot.Active ? market.ChangeBps(company, ProcessedDay) : 0;
            }
            if (target == 0) RealizeAugmentBonus(p, context.PlayerId, company);
            p.Shares[company] = target;
            if (delta < 0) p.AugmentSoldCompanies.Add(company);
            if (delta > 0) p.AugmentBuyDays[company].Add(ProcessedDay);
            if (target == 0) { p.Streak[company] = 0; ResetAugmentHoldingSession(p, company); }
            fills[company].Add(new StockFill { playerId = context.PlayerId, day = ProcessedDay, quantity = delta });
            return new RuleResult();
        }
        public PortfolioState GetPortfolio(string playerId)
        {
            if (!stockPlayers.TryGetValue(playerId, out var p)) return new PortfolioState { holdings = new PortfolioHolding[0], augments = new string[0], candidates = new string[0], insights = new StockInsight[0] };
            var state = new PortfolioState { processedDay = ProcessedDay, usedSlots = p.Shares.Values.Sum(), informationDiscount = p.Discount, augmentChosen = p.Chosen,
                draftSharesRemaining = p.DraftSharesRemaining,
                priorityUsed = p.PriorityUsed, concentrationCompany = p.Focus, augments = p.Augments.ToArray(), candidates = (string[])p.Candidates.Clone(),
                candidateRerolled = (bool[])p.CandidateRerolled.Clone(), downturnEntries = p.DownturnEntries,
                realizedAugmentBonus = p.RealizedAugmentBonus.Values.Sum(),
                holdings = p.Shares.Select(v => BuildHolding(playerId, p, v.Key)).ToArray(),
                insights = Array.Empty<StockInsight>() };
            DecorateLeveragePortfolio(playerId, state); // [실험] 풀베팅
            return state;
        }
        public RuleResult TradeShares(RequestContext c, ShareOrder[] requested)
        {
            string error = CheckContext(c, Protocol.Selection); if (error != "") return new RuleResult(error);
            if (allLocked) return new RuleResult("ORDER_LOCKED");
            var p = stockPlayers[c.PlayerId];
            if (requested == null || requested.Length == 0 || requested.Length > InvestmentRules.CompanyIds.Length - 1 || requested.Any(v => v == null)) return new RuleResult("INVALID_SHARE_ORDER");
            if (requested.Select(v => v.companyId).Distinct().Count() != requested.Length) return new RuleResult("DUPLICATE_COMPANY");
            var candidate = new Dictionary<string, int>(p.Shares);
            foreach (var v in requested)
            {
                if (v.companyId == "BANK") return new RuleResult("AUTOMATIC_BANK");
                if (v.companyId == null || !candidate.ContainsKey(v.companyId)) return new RuleResult("INVALID_COMPANY");
                int cap = StockRules.ShareLimit(p.Augments.ToArray(), v.companyId);
                if (v.targetShares < 0 || v.targetShares > cap) return new RuleResult("SHARE_LIMIT");
                candidate[v.companyId] = v.targetShares;
            }
            if (candidate.Values.Sum() > StockRules.Slots) return new RuleResult("PORTFOLIO_FULL");
            int purchased = requested.Sum(v => Math.Max(0, v.targetShares - p.Shares[v.companyId]));
            if (purchased > p.DraftSharesRemaining) return new RuleResult("DRAFT_SHARE_LIMIT");
            var plans = GetReservations(c.PlayerId);
            foreach (var v in requested)
            {
                var ranges = plans.FirstOrDefault(i => i.companyId == v.companyId)?.intervals;
                if (v.targetShares > 0 && ranges?.Length > 0 && ranges.All(i => i.exitDay <= ProcessedDay))
                    return new RuleResult("INVALID_DAY");
            }
            foreach (var v in requested)
                if (players.Where(id => id != c.PlayerId).Sum(id => stockPlayers[id].Shares[v.companyId]) + v.targetShares > StockRules.Supply)
                {
                    if (p.Augments.Contains("OPPORTUNITY") && p.OpportunityTurn != turn)
                    { p.OpportunityTurn = turn; p.Discount = Math.Min(4, p.Discount + 2); p.PendingDiscount = 2; }
                    return new RuleResult("INSUFFICIENT_SHARES");
                }
            foreach (var v in requested)
            {
                foreach (var slot in p.Slots.Where(x => x.Claim == v.companyId).Skip(v.targetShares))
                { slot.Claim = null; slot.Plan = Array.Empty<Interval>(); }
            }
            foreach (var v in requested)
            {
                int previousShares = p.Shares[v.companyId];
                int existing = p.Slots.Count(x => x.Claim == v.companyId);
                foreach (var slot in p.Slots.Where(x => x.Claim == null).Take(v.targetShares - existing))
                    slot.Claim = v.companyId;
                var plan = plans.FirstOrDefault(i => i.companyId == v.companyId)?.intervals ?? Array.Empty<Interval>();
                foreach (var slot in p.Slots.Where(x => x.Claim == v.companyId)) slot.Plan = plan;
                if (v.targetShares == 0) RealizeAugmentBonus(p, c.PlayerId, v.companyId);
                p.Shares[v.companyId] = v.targetShares;
                if (v.targetShares > previousShares)
                {
                    p.AugmentBuyDays[v.companyId].Add(ProcessedDay);
                    fills[v.companyId].Add(new StockFill { playerId = c.PlayerId, day = ProcessedDay, quantity = v.targetShares - previousShares });
                }
                if (v.targetShares < previousShares) p.AugmentSoldCompanies.Add(v.companyId);
                if (v.targetShares == 0) { p.Streak[v.companyId] = 0; ResetAugmentHoldingSession(p, v.companyId); }
            }
            p.DraftSharesRemaining -= purchased;
            return new RuleResult();
        }
        private static void ResetAugmentHoldingSession(StockPlayer p, string company)
        {
            p.AugmentBuyDays[company].Clear();
            p.AugmentHeldDays[company] = 0;
            p.AugmentSoldCompanies.Remove(company);
        }
        private void RealizeAugmentBonus(StockPlayer p, string player, string company)
        {
            p.RealizedAugmentBonus[company] += EstimateAugmentBonus(player, company);
        }
        public void BeginDraftPick(string playerId) => stockPlayers[playerId].DraftSharesRemaining = StockRules.SharesPerPick;
        public void BeginAugmentSelection()
        {
            foreach (var id in players)
            {
                var p = stockPlayers[id];
                var random = new Random(unchecked(stockSeed ^ turn * 7919 ^ Array.IndexOf(players, id) * 397));
                var available = StockRules.Augments.Where(a => !p.Augments.Contains(a)).ToList();
                var shuffled = available.OrderBy(a => random.Next()).ToArray();
                p.Candidates = shuffled.Take(3).ToArray();
                if (LeverageRules.Preview && turn == 1) // [실험] 녹화용: 풀베팅을 맨 앞 후보로(시간 초과 자동 선택도 이것)
                    p.Candidates = new[] { LeverageRules.Id }.Concat(p.Candidates.Where(c => c != LeverageRules.Id)).Take(3).ToArray();
                p.CandidateDeck = shuffled.Where(a => !p.Candidates.Contains(a)).ToArray();
                p.CandidateRerolled = new bool[p.Candidates.Length];
                p.Chosen = false;
            }
        }
        public RuleResult ChooseAugment(RequestContext c, string id, string company)
        {
            string error = CheckContext(c, StockRules.AugmentPhase); if (error != "") return new RuleResult(error);
            var p = stockPlayers[c.PlayerId];
            if (p.Chosen) return new RuleResult("AUGMENT_ALREADY_CHOSEN");
            if (id == null || !p.Candidates.Contains(id)) return new RuleResult("INVALID_AUGMENT");
            p.Augments.Clear();
            p.DownturnEntries = 0; p.EnteredDownturns.Clear(); p.ConvertedDownturns.Clear();
            p.PriorityUsed = false; p.Focus = null; p.Discount = 0; p.PendingDiscount = 0;
            foreach (string firm in InvestmentRules.CompanyIds) {
                ResetAugmentHoldingSession(p, firm); p.RealizedAugmentBonus[firm] = 0;
            }
            p.Augments.Add(id); p.Chosen = true;
            return new RuleResult();
        }
        public RuleResult RerollAugment(RequestContext c, string id)
        {
            string error = CheckContext(c, StockRules.AugmentPhase); if (error != "") return new RuleResult(error);
            var p = stockPlayers[c.PlayerId];
            if (p.Chosen) return new RuleResult("AUGMENT_ALREADY_CHOSEN");
            int slot = id == null ? -1 : Array.IndexOf(p.Candidates, id);
            if (slot < 0) return new RuleResult("INVALID_AUGMENT");
            if (p.CandidateRerolled[slot]) return new RuleResult("AUGMENT_ALREADY_REROLLED");
            if (p.CandidateDeck.Length == 0) return new RuleResult("NO_AUGMENT_CANDIDATES");
            p.Candidates[slot] = p.CandidateDeck[0];
            p.CandidateDeck = p.CandidateDeck.Skip(1).ToArray();
            p.CandidateRerolled[slot] = true;
            return new RuleResult();
        }
        public bool AllAugmentsChosen => players.All(id => stockPlayers[id].Chosen);
        public void CompleteAugmentSelection()
        {
            foreach (var id in players.Where(id => !stockPlayers[id].Chosen))
                ChooseAugment(new RequestContext("", turn, StockRules.AugmentPhase, id), stockPlayers[id].Candidates[0], "AI");
        }
        public RuleResult ConsumePriority(string playerId)
        {
            var p = stockPlayers[playerId];
            if (!p.Augments.Contains("PRIORITY") || p.PriorityUsed) return new RuleResult("PRIORITY_UNAVAILABLE");
            p.PriorityUsed = true; return new RuleResult();
        }
        public void SimulateDay()
        {
            if (ProcessedDay >= 30) return;
            int day = ++ProcessedDay;
            foreach (var entry in stockPlayers)
            {
                var p = entry.Value;
                bool leverageHeld = false; decimal leverageChange = 0; // [실험] 풀베팅
                var heldCompanies = new HashSet<string>();
                foreach (var slot in p.Slots)
                {
                    // 실시간 투자 중 빈 슬롯은 현금 대기 상태다. 실제로 BANK를
                    // 선택한 슬롯만 BANK 수익을 받으며, 아무 주식도 없다고 해서
                    // 자동으로 예금 수익이 붙지 않도록 한다.
                    string company = liveTrading ? (slot.Active ? slot.Claim ?? "BANK" : null) : Invested(slot, day) ? slot.Claim : "BANK";
                    if (string.IsNullOrEmpty(company)) continue;
                    if (company != "BANK") heldCompanies.Add(company);
                    // Outside the BANK reservation, idle slots remain cash without market returns.
                    if (!liveTrading && company == "BANK" && p.BankPlan.Length > 0 && !p.BankPlan.Any(i => i.entryDay <= day && day <= i.exitDay)) continue;
                    // Each slot represents a fixed share of the turn's starting capital.
                    // Sum chart percentage-point differences across held days, without price ratios or compounding.
                    decimal change = (market.ChangeBps(company, day) - market.ChangeBps(company, day - 1)) / 10000m;
                    // 매수가 = 산 날 봉의 종가(양봉이면 맨 위, 음봉이면 맨 아래). 산 날의 등락은 받지 않고
                    // 다음 날부터 평소처럼 오르내린다.
                    if (liveTrading && slot.Active && slot.BoughtDay == day - 1)
                    {
                        change = 0m;
                        slot.EntryBps = market.ChangeBps(company, day);
                    }
                    // Hidden protection changes the holder's daily return, never the shared chart or its prelude.
                    if (day >= 26 && company != "BANK" && p.Augments.Contains("HIDDEN_LOSS_CONTROL"))
                        change *= change < 0 ? .2m : .5m;
                    if (change < 0 && company != "BANK" && p.Augments.Contains("DOWNTURN_EXPLORER"))
                    {
                        // A region is a maximal run of strictly negative daily chart differences.
                        int start = day;
                        while (start > 1 && market.ChangeBps(company, start - 1) < market.ChangeBps(company, start - 2)) start--;
                        string region = company + ":" + start;
                        if (p.DownturnEntries < 3 && p.EnteredDownturns.Add(region) && ++p.DownturnEntries == 3)
                            p.ConvertedDownturns.Add(region);
                        if (p.ConvertedDownturns.Contains(region)) change = -change;
                    }
                    p.Gain[company] += change;
                    if (AddLeverageSlot(entry.Key, company, change)) { leverageHeld = true; leverageChange = change; }
                    p.DailyQuantity[company][day]++;
                    if (!liveTrading && slot.Claim != null && slot.Plan.Length > 0 && slot.Plan.Max(i => i.exitDay) == day)
                    {
                        if (p.Shares[slot.Claim] == 1) RealizeAugmentBonus(p, players.First(id => stockPlayers[id] == p), slot.Claim);
                        p.Shares[slot.Claim]--;
                        if (p.Shares[slot.Claim] == 0)
                        {
                            p.Streak[slot.Claim] = 0;
                            ResetAugmentHoldingSession(p, slot.Claim);
                        }
                        slot.Claim = null;
                        slot.Plan = Array.Empty<Interval>();
                    }
                }
                foreach (var company in heldCompanies)
                    p.AugmentHeldDays[company]++;
                CloseLeverageDay(entry.Key, p, day, leverageChange, leverageHeld);
            }
        }
        /// <summary>지금 들고 있고 체결이 확정된(산 날 봉이 닫힌) 주식들의 평균 매수가(평단가, 0일 대비 bps)와 그중 가장 이른 체결일.</summary>
        private (int average, int firstDay) AverageEntry(StockPlayer p, string company)
        {
            var held = p.Slots.Where(s => s.Active && s.Claim == company && s.BoughtDay >= 0 && s.BoughtDay < ProcessedDay).ToArray();
            if (held.Length == 0 || company == "BANK") return (0, 0);
            return ((int)Math.Round(held.Average(s => (double)s.EntryBps), MidpointRounding.AwayFromZero), held.Min(s => s.BoughtDay) + 1);
        }
        private static Interval[] HeldIntervals(int[] quantities)
        {
            var result = new List<Interval>();
            for (int day = 1; day <= 30; day++)
            {
                if (quantities[day] == 0) continue;
                int first = day;
                while (day < 30 && quantities[day + 1] > 0) day++;
                result.Add(new Interval { entryDay = first, exitDay = day });
            }
            return result.ToArray();
        }
        public void LockPortfolios()
        {
            if (allLocked) return;
            if (!liveTrading) foreach (var id in players) ApplyStockPlans(id);
            while (ProcessedDay < 30) SimulateDay();
            foreach (var id in players)
                orders[id] = stockPlayers[id].DailyQuantity.Where(v => v.Value.Max() > 0).Select(v => new Investment {
                    companyId = v.Key, weightBps = v.Value.Max() * 10000 / StockRules.Slots, intervals = HeldIntervals(v.Value) }).ToArray();
            stockReturns[turn] = players.ToDictionary(id => id, id => stockPlayers[id].Gain.ToDictionary(
                v => v.Key, v => StockCompanyRate(id, v.Key, (int)Math.Round(10000m * v.Value / Math.Max(1, stockPlayers[id].DailyQuantity[v.Key].Max())))
                    + (int)Math.Round(10000m * LeverageExtra(id, v.Key) / Math.Max(1, stockPlayers[id].DailyQuantity[v.Key].Max()))));
            stockHistory[turn] = players.ToDictionary(id => id, id => stockPlayers[id].DailyQuantity.ToDictionary(v => v.Key, v => v.Value.Max()));
            allLocked = true;
        }
        private Investment[] BuildStockInvestments(string playerId)
        {
            var plans = GetReservations(playerId);
            return StockHoldings(playerId).Where(v => v.Value > 0 && v.Key != "BANK").Select(v => new Investment {
                companyId = v.Key,
                intervals = plans.FirstOrDefault(i => i.companyId == v.Key)?.intervals is Interval[] ranges && ranges.Length > 0
                    ? ranges : Array.Empty<Interval>()
            }).Concat(plans.Where(i => i.companyId == "BANK")).ToArray();
        }
        private void ApplyStockPlans(string playerId)
        {
            var plans = BuildStockInvestments(playerId);
            stockPlayers[playerId].BankPlan = plans.FirstOrDefault(i => i.companyId == "BANK")?.intervals ?? Array.Empty<Interval>();
            foreach (var slot in stockPlayers[playerId].Slots.Where(s => s.Claim != null))
                slot.Plan = plans.Single(i => i.companyId == slot.Claim).intervals;
        }
        private readonly Dictionary<int, Dictionary<string, Dictionary<string, int>>> stockReturns = new Dictionary<int, Dictionary<string, Dictionary<string, int>>>();
        private int StockHistoryRate(string player, string company, int requestedTurn) => stockReturns[requestedTurn][player][company];
        private int StockSharesForHistory(string player, string company, int requestedTurn)
            => stockHistory.TryGetValue(requestedTurn, out var snapshot) ? snapshot[player][company] : stockPlayers[player].Shares[company];
        private int StockCompanyRate(string player, string company, int raw, bool includeNewAugments = true)
        {
            var p = stockPlayers[player]; int rate = Math.Max(-10000, raw);
            if (p.Augments.Contains("DIVERSIFY") && p.DailyQuantity.Values.Count(q => q[30] >= 3) >= 3 && rate < 0) rate = rate * 80 / 100;
            if (p.Augments.Contains("LONG_TERM") && p.DailyQuantity[company].Skip(1).Count(q => q > 0) >= 10 && rate > 0) rate *= 3;
            if (includeNewAugments && rate > 0 && SteadyBuyReady(player, company))
                rate = rate * 3;
            if (includeNewAugments && rate > 0 && HoldToEndReady(player, company))
                rate = rate * 5;
            return rate;
        }
        private long EstimateAugmentBonus(string player, string company)
        {
            if (!turnStartAssets.TryGetValue(player, out var investable)) return 0;
            int heldDays = stockPlayers[player].DailyQuantity[company].Max();
            if (heldDays <= 0) return 0;
            long allocated = investable * heldDays / StockRules.Slots;
            decimal gain = stockPlayers[player].Gain[company];
            long rawProfit = (long)Math.Round(investable * gain / StockRules.Slots, MidpointRounding.AwayFromZero);
            int rawRate = (int)Math.Round(10000m * gain / heldDays);
            int baseRate = StockCompanyRate(player, company, rawRate, false);
            int fullRate = StockCompanyRate(player, company, rawRate, true);
            return Settlement.Profit(allocated, fullRate - baseRate);
        }
        private long EstimateStockAssets(string player)
        {
            long investable = turnStartAssets.TryGetValue(player, out var start) ? start : 0;
            long profit = 0;
            var p = stockPlayers[player];
            profit += p.RealizedAugmentBonus.Values.Sum();
            foreach (var v in p.DailyQuantity.Where(v => v.Value.Max() > 0))
            {
                int heldDays = v.Value.Max();
                long allocated = investable * heldDays / StockRules.Slots;
                long rawProfit = (long)Math.Round(investable * p.Gain[v.Key] / StockRules.Slots, MidpointRounding.AwayFromZero);
                int rawRate = (int)Math.Round(10000m * p.Gain[v.Key] / heldDays);
                int baseRate = StockCompanyRate(player, v.Key, rawRate, false);
                profit += rawProfit + Settlement.Profit(allocated, baseRate - rawRate) + EstimateAugmentBonus(player, v.Key);
                profit += LeverageExtraProfit(player, v.Key, investable); // [실험] 풀베팅
            }
            return Math.Max(0, investable + profit);
        }
        private PlayerSettlement SettleStockPlayer(string player)
        {
            // Stock-mode information is paid with coins, not investment assets.
            long investable = turnStartAssets[player], profit = 0;
            var p = stockPlayers[player];
            var result = new PlayerSettlement { playerId = player, startingAssets = turnStartAssets[player] };
            result.augmentBonus = p.RealizedAugmentBonus.Values.Sum();
            profit += result.augmentBonus;
            foreach (var v in p.DailyQuantity.Where(v => v.Value.Max() > 0))
            {
                long allocated = investable * v.Value.Max() / StockRules.Slots;
                long rawProfit = (long)Math.Round(investable * p.Gain[v.Key] / StockRules.Slots, MidpointRounding.AwayFromZero);
                int rawRate = (int)Math.Round(10000m * p.Gain[v.Key] / v.Value.Max());
                int rate = StockCompanyRate(player, v.Key, rawRate);
                int baseRate = StockCompanyRate(player, v.Key, rawRate, false);
                long baseAmount = rawProfit + Settlement.Profit(allocated, baseRate - rawRate);
                long amount = rawProfit + Settlement.Profit(allocated, rate - rawRate);
                long bonus = amount - baseAmount;
                // [실험] 풀베팅: 레버리지로 더 붙는 손익은 다른 증강 계산 뒤에 그대로 더한다(증강 보너스로 표시).
                long leverageProfit = LeverageExtraProfit(player, v.Key, investable);
                if (leverageProfit != 0 || LeverageExtra(player, v.Key) != 0) {
                    amount += leverageProfit; bonus += leverageProfit;
                    rate += (int)Math.Round(10000m * LeverageExtra(player, v.Key) / v.Value.Max());
                }
                result.baseProfit += baseAmount; result.augmentBonus += bonus;
                result.companyProfits.Add(new CompanyProfit { companyId = v.Key, allocatedAssets = allocated, profit = amount, baseProfit = baseAmount, augmentBonus = bonus, returnBps = rate });
                profit += amount;
            }
            result.endingAssets = Math.Max(0, investable + profit); result.profit = result.endingAssets - result.startingAssets;
            result.turnReturnBps = Settlement.ReturnBps(result.startingAssets, result.endingAssets);
            return result;
        }
        public int InformationDiscount(string playerId) => stockPlayers.TryGetValue(playerId, out var p) ? p.Discount : 0;
        public void ConsumeInformationDiscount(string playerId, int days) => stockPlayers[playerId].Discount -= days;
        public VisibleInformationWindow[] AnalysisWindows(string playerId)
        {
            if (turn <= 1 || !stockPlayers.TryGetValue(playerId, out var p)) return new VisibleInformationWindow[0];
            var previous = markets[turn - 1];
            return InvestmentRules.CompanyIds.Where(id =>
                p.Augments.Contains("TREND") && Enumerable.Range(28, 3).All(d => previous.ChangeBps(id, d) > previous.ChangeBps(id, d - 1)))
                .Select(id => new VisibleInformationWindow { companyId = id, recordId = "augment-" + turn + "-" + playerId + "-" + id, source = "AUGMENT", startDay = 1,
                    dailyChangesBps = GetWindow(turn, id, 1, 3), dailyOpenBps = GetOpenWindow(turn, id, 1, 3) }).ToArray();
        }
    }
}
