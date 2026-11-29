namespace BlackWhale.Shared
{
    /// <summary>
    /// [실험] 증강 "풀베팅 (위험)": 게임 전체에서 딱 한 번, 실시간 매매 중에 BANK가 아닌 기업 하나에 레버리지를 건다.
    /// 건 다음 날부터 그 턴이 끝날 때까지 그 기업의 하루 등락이 수익·손실 모두 2배로 계산된다.
    /// 건 뒤 누적 수익률(2배 적용)이 -30% 이하가 되면 그날 종가에 그 기업 주식이 모두 강제 청산된다.
    /// 누가 걸었는지는 공개하지 않고 "누군가 걸었다"는 수만 모두에게 알린다. 교환 턴에는 쓸 수 없다.
    /// </summary>
    public static class LeverageRules
    {
        public const string Id = "LEVERAGE";
        public const string Use = "USE_LEVERAGE";
        public const int Multiplier = 2;
        public const int LiquidationBps = -3000;
        /// <summary>녹화용 메뉴 'BlackWhale/레버리지 증강 바로 보기'. 켜면 1턴 증강 후보 맨 앞에 풀베팅이 나오고 봇도 고른다.
        /// (도메인 리로드가 꺼져 있어 static 값이 남으므로 Play할 때마다 UsePreview로 다시 정한다.)</summary>
        public static bool Preview { get; private set; }
        public const string PreviewPrefKey = "BlackWhale.LeveragePreview";
        public static void UsePreview(bool on) { Preview = on; }
        public static string Label(PortfolioState p, string company)
        {
            if (p == null || string.IsNullOrEmpty(p.leverageCompany) || p.leverageCompany != company || p.leverageTurn <= 0) return "";
            return p.leverageLiquidated ? "청산됨" : "×" + Multiplier + " " + (p.leverageReturnBps >= 0 ? "+" : "") + (p.leverageReturnBps / 100f).ToString("0.0") + "%";
        }
        /// <summary>이번 턴에 이 계좌가 레버리지 버튼을 누를 수 있는지(버튼 표시용).</summary>
        public static bool CanUse(PublicState s, PortfolioState p, string company)
            => s != null && p != null && s.stockSystem && s.phase == Protocol.Investment && !s.swapTurn && !s.paused
               && company != "BANK" && p.augments != null && System.Array.IndexOf(p.augments, Id) >= 0
               && p.leverageTurn == 0 && p.processedDay < 30;
    }
    public interface ILeverageMarket
    {
        RuleResult UseLeverage(RequestContext context, string company);
        /// <summary>이번 턴에 레버리지를 건 사람 수 / 강제 청산된 사람 수(누구인지는 숨김).</summary>
        int LeveragedThisTurn { get; }
        int LiquidatedThisTurn { get; }
    }
}
