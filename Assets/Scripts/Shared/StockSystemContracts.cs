using System;
using System.Collections.Generic;
using System.Linq;

namespace BlackWhale.Shared
{
    public static class StockRules
    {
        public const long InitialAssets = 100000000;
        public const int Turns = 6, Supply = 20, Slots = 30, PersonalLimit = 10;
        public const int BankSupply = 120, DraftSeconds = 7, DraftRounds = 2, SharesPerPick = 15, DaySeconds = 2, InvestmentSeconds = 30 * DaySeconds;
        // ProcessedDay is the number of completed closes; highlight the day currently in progress.
        public static int? CurrentDay(PublicState state, PortfolioState portfolio) => state?.stockSystem == true
            && state.phase == Protocol.Investment && portfolio != null ? Math.Min(30, Math.Max(1, portfolio.processedDay + 1)) : (int?)null;
        public const string AugmentPhase = "AUGMENT_SELECTION";
        public const string Position = "SET_STOCK_POSITION";
        public const string Trade = "DRAFT_SHARES", Pass = "PASS_DRAFT", Choose = "CHOOSE_AUGMENT", Priority = "USE_DRAFT_PRIORITY";
        public const string Reroll = "REROLL_AUGMENT";
        public const string RiskCategory = "(위험)", LongTermCategory = "(장기)", DiversifyCategory = "(분산)", AttackCategory = "(공격)";
        public static readonly string[] Augments = { "BIO_RESEARCH", "SPACE_PIONEER", "DIVERSIFY", "LONG_TERM", "HIDDEN_LOSS_CONTROL", "CONCENTRATION", "STEADY_BUY", "HOLD_TO_END", "DOWNTURN_EXPLORER" };
        private static readonly Dictionary<string, string> _nameOverrides = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> _descOverrides = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> _catOverrides = new Dictionary<string, string>();
        public static void SetNameOverride(string id, string v) => _nameOverrides[id] = v;
        public static void SetDescriptionOverride(string id, string v) => _descOverrides[id] = v;
        public static void SetCategoryOverride(string id, string v) => _catOverrides[id] = v;
        public static void ClearOverrides(string id) { _nameOverrides.Remove(id); _descOverrides.Remove(id); _catOverrides.Remove(id); }

        public static string Category(string id)
        {
            if (id != null && _catOverrides.TryGetValue(id, out var ov)) return ov;
            switch (id)
            {
                case "BIO_RESEARCH": case "SPACE_PIONEER": case "CONCENTRATION": return RiskCategory;
                case "LONG_TERM": case "STEADY_BUY": case "HOLD_TO_END": return LongTermCategory;
                case "DIVERSIFY": case "HIDDEN_LOSS_CONTROL": case "DOWNTURN_EXPLORER": return DiversifyCategory;
                default: return "";
            }
        }
        public static int ShareLimit(string[] augments, string company)
        {
            if (company == "BANK") return Slots;
            if (company == "BIO" && augments?.Contains("BIO_RESEARCH") == true || company == "SPACE" && augments?.Contains("SPACE_PIONEER") == true) return 15;
            return augments?.Contains("CONCENTRATION") == true ? 12 : PersonalLimit;
        }
        public static string Name(string id)
        {
            if (id != null && _nameOverrides.TryGetValue(id, out var ov)) return ov;
            if (id == "STEADY_BUY") return "분할 매수";
            if (id == "HOLD_TO_END") return "끝까지 보유";
            string[] names = { "바이오 연구원", "우주 개척자", "위험 분산", "장기 투자의 힘", "HIDDEN 손실 제어", "집중 투자자", "분할 매수", "끝까지 보유", "하락장 탐색기" };
            int i = Array.IndexOf(Augments, id); return i < 0 ? id ?? "" : names[i];
        }
        public static string Description(string id)
        {
            if (id != null && _descOverrides.TryGetValue(id, out var ov)) return ov;
            switch (id)
            {
                case "PRIORITY": return "게임당 1회, 아직 시작하지 않은 내 차례를 한 자리 앞당깁니다.";
                case "FLEXIBLE": return "여러 기업 동시 주문은 기본 규칙으로 통합되었습니다. 이 증강은 새 후보로 등장하지 않습니다.";
                case "OPPORTUNITY": return "유효 매수가 잔여 물량 부족으로 실패하면 턴당 1회, 다음 정보 구매에 쓸 2일 할인권을 받습니다.";
                case "TREND": return "직전 턴 마지막 3일 연속 상승 기업의 이번 턴 1~3일 정보를 추가 확인합니다.";
                case "BIO_RESEARCH": return "BIO 주식을 최대 15주까지 보유할 수 있습니다.";
                case "SPACE_PIONEER": return "SPACE 주식을 최대 15주까지 보유할 수 있습니다.";
                case "DOWNTURN_EXPLORER": return "서로 다른 하락 구간에 3번 진입할 때마다 세 번째 구간의 보유 손실을 모두 수익으로 바꿉니다. 연속 하락은 한 구간이며, 재매수해도 중복 집계하지 않습니다.";
                case "DIVERSIFY": return "기업별 3주 이상으로 3개 이상 보유하면 각 기업 손실의 20%를 완화합니다.";
                case "LONG_TERM": return "한 턴 안에서 같은 기업을 누적 10일 이상 보유하면 해당 기업의 양수 수익률을 총 3배로 받습니다.";
                case "HIDDEN_LOSS_CONTROL": return "BANK를 제외한 기업의 hidden 구간(26~30일)에서 보유한 날의 손실은 20%, 수익은 50%만 적용합니다. 22~25일 전조에는 적용하지 않습니다.";
                case "CONCENTRATION": return "모든 기업의 개인 보유 한도를 12주로 높입니다. BIO·SPACE 15주 증강이 있으면 더 높은 한도를 적용합니다.";
            case "STEADY_BUY": return "같은 기업을 서로 다른 날 2번 이상 나누어 매수하고 12일 이상 보유하면 해당 기업의 수익률을 3배로 받습니다.";
            case "HOLD_TO_END": return "기업을 25일 이상 보유하고 해당 턴 마지막 날까지 매도하지 않으면 해당 기업의 수익률을 5배로 받습니다. 1~25일 보유 후 히든 구간에서 매도하면 조건이 충족되지 않습니다.";
            default: return "";
            }
        }
    }
    [Serializable] public sealed class ShareOrder { public string companyId; public int targetShares; }
    [Serializable] public struct StockFill { public string playerId; public int day, quantity; }
    [Serializable] public sealed class ShareOwner { public string playerId; public int shares, reserved; }
    [Serializable] public sealed class CompanyShareState
    {
        public string companyId;
        public int totalShares = StockRules.Supply;
        public ShareOwner[] owners;
        public StockFill[] fills;
    }
    [Serializable] public sealed class PortfolioHolding
    {
        public string companyId;
        public int shares, activeShares, consecutiveTurns;
        public int buyDays, heldDays;
        public bool steadyBuyReady, holdToEndReady;
        public long estimatedAugmentBonus;
    }
    [Serializable] public sealed class StockInsight { public string companyId, message; public int probabilityBps; }
    [Serializable] public sealed class PortfolioState
    {
        public int processedDay;
        public int capacity = StockRules.Slots, usedSlots, informationDiscount;
        public int draftSharesRemaining = StockRules.SharesPerPick;
        public PortfolioHolding[] holdings;
        public string[] augments, candidates;
        public bool[] candidateRerolled;
        public int downturnEntries;
        public bool augmentChosen, priorityUsed;
        public string concentrationCompany;
        public long realizedAugmentBonus;
        public StockInsight[] insights;
        public int CashSlots => capacity - usedSlots;
        public int AvailableToBuy(CompanyShareState market)
        {
            if (market == null) return 0;
            int mine = holdings?.FirstOrDefault(h => h.companyId == market.companyId)?.activeShares ?? 0;
            int supply = market.totalShares - (market.owners?.Sum(o => o.shares) ?? 0);
            return Math.Max(0, Math.Min(CashSlots, Math.Min(LimitFor(market.companyId) - mine, supply)));
        }
        public int LimitFor(string company) => StockRules.ShareLimit(augments, company);
    }
    public interface IStockMarketSystem
    {
        bool StockEnabled { get; }
        CompanyShareState[] GetShareMarket();
        LiveAssetRow[] GetLiveAssets();
        PortfolioState GetPortfolio(string playerId);
        void BeginDraftPick(string playerId);
        RuleResult TradeShares(RequestContext context, ShareOrder[] orders);
        void BeginAugmentSelection();
        RuleResult ChooseAugment(RequestContext context, string id, string company);
        RuleResult RerollAugment(RequestContext context, string id);
        bool AllAugmentsChosen { get; }
        void CompleteAugmentSelection();
        RuleResult ConsumePriority(string playerId);
        int ProcessedDay { get; }
        void BeginLiveTrading();
        RuleResult SetPosition(RequestContext context, ShareOrder order);
        void SimulateDay();
        void LockPortfolios();
        int InformationDiscount(string playerId);
        void ConsumeInformationDiscount(string playerId, int days);
        VisibleInformationWindow[] AnalysisWindows(string playerId);
    }
}
