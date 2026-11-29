using System;
using System.Collections.Generic;
using System.Linq;
using BlackWhale.Shared;

namespace BlackWhale.Rules
{
    /// <summary>
    /// [실험] 그래프 그리기 턴. 규칙과 조정값은 <see cref="DrawRules"/> 참고.
    /// 그리기 단계에서 모은 그림 중 1장을 뽑아, 6개 기업 중 1곳(BANK 제외)의 이번 턴 주가를 그 그림으로 바꾼다.
    /// 바꾸는 시점은 정보 탐색 전이라 공개 날짜·정보 구매·실시간 매매·정산이 모두 바뀐 주가를 그대로 쓴다.
    /// </summary>
    public sealed partial class MarketService : IDrawMarket
    {
        private readonly Dictionary<string, int[]> drawings = new Dictionary<string, int[]>();
        private readonly HashSet<string> drawnByHand = new HashSet<string>();
        private string[] drawOrder = new string[0]; // 공개 카드 순서(A, B, C, D) = 이 순서의 플레이어 그림
        private string drawAuthor, drawCompany;
        private bool drawingTurn, drawingApplied;

        public bool DrawingTurn => drawingTurn;
        public bool DrawingApplied => drawingApplied;

        private void ClearDrawing()
        {
            drawings.Clear(); drawnByHand.Clear(); drawOrder = new string[0];
            drawAuthor = drawCompany = null; drawingTurn = drawingApplied = false;
        }

        public void BeginDrawing()
        {
            ClearDrawing();
            drawingTurn = true;
        }

        public RuleResult SubmitDrawing(RequestContext context, int[] points)
        {
            string error = CheckContext(context, DrawRules.Phase);
            if (error != "") return new RuleResult(error);
            if (!drawingTurn || drawingApplied) return new RuleResult(ErrorCodes.WrongPhase);
            if (!DrawRules.IsValid(points)) return new RuleResult("INVALID_DRAWING");
            // 마감 전에는 다시 그려서 바꿀 수 있다.
            drawings[context.PlayerId] = (int[])points.Clone();
            drawnByHand.Add(context.PlayerId);
            return new RuleResult();
        }

        public bool AllDrawingsSubmitted => drawingTurn && players.All(drawnByHand.Contains);
        public string[] DrawingSubmitters => players.Where(drawnByHand.Contains).ToArray();

        private Random DrawRandom => new Random(unchecked(stockSeed * 31 + turn * 92821 + 17));

        public void CompleteDrawing()
        {
            if (!drawingTurn || drawingApplied) return;
            var random = DrawRandom;
            for (int i = 0; i < players.Length; i++)
                if (!drawings.ContainsKey(players[i]))
                    drawings[players[i]] = DrawRules.AutoDrawing(unchecked(stockSeed ^ turn * 7349 ^ (i + 1) * 104729));
            // 카드 순서는 섞는다: 자리 순서로 누가 그렸는지 알 수 없게.
            drawOrder = players.OrderBy(id => random.Next()).ToArray();
            drawAuthor = drawOrder[random.Next(drawOrder.Length)];
            var companies = InvestmentRules.CompanyIds.Where(id => id != "BANK").ToArray();
            drawCompany = companies[random.Next(companies.Length)];
            int[] path = DrawRules.ToPath(drawings[drawAuthor], drawCompany, random.Next());
            ReplaceCompanyPath(drawCompany, path);
            drawingApplied = true;
        }

        private void ReplaceCompanyPath(string company, int[] path)
        {
            var data = new MarketData { turn = turn, companies = InvestmentRules.CompanyIds.Select(id => new CompanyMarketData {
                companyId = id, publicBundleIndices = new int[0],
                dailyChangesBps = id == company ? (int[])path.Clone() : market.AllDays(id) }).ToArray() };
            var book = new MarketBook(data, rules);
            market = book; markets[turn] = book;
        }

        public DrawingCard[] DrawingCards => !drawingApplied ? new DrawingCard[0] : drawOrder.Select((id, i) =>
            new DrawingCard { label = DrawRules.Labels[i % DrawRules.Labels.Length], points = DrawRules.VisiblePart(drawings[id]) }).ToArray();

        public int[] OwnDrawing(string playerId)
            => drawingTurn && playerId != null && drawings.TryGetValue(playerId, out var points) ? (int[])points.Clone() : null;

        public string DrawAuthor => drawingApplied ? drawAuthor : null;
        public string DrawCompany => drawingApplied ? drawCompany : null;
        public string DrawAuthorLabel => drawingApplied ? DrawRules.Labels[Array.IndexOf(drawOrder, drawAuthor) % DrawRules.Labels.Length] : null;

        /// <summary>개발자 모드 '이전 단계'용: 그림·정답·바뀐 주가를 함께 되돌린다.</summary>
        private Action CaptureDrawState()
        {
            var savedDrawings = drawings.ToDictionary(p => p.Key, p => (int[])p.Value.Clone());
            var savedHand = new HashSet<string>(drawnByHand);
            var savedOrder = (string[])drawOrder.Clone();
            string savedAuthor = drawAuthor, savedCompany = drawCompany;
            bool savedTurn = drawingTurn, savedApplied = drawingApplied;
            var savedBook = market; int savedBookTurn = turn;
            return () =>
            {
                drawings.Clear(); foreach (var p in savedDrawings) drawings[p.Key] = (int[])p.Value.Clone();
                drawnByHand.Clear(); drawnByHand.UnionWith(savedHand);
                drawOrder = (string[])savedOrder.Clone(); drawAuthor = savedAuthor; drawCompany = savedCompany;
                drawingTurn = savedTurn; drawingApplied = savedApplied;
                if (savedBook != null && savedBookTurn == turn) { market = savedBook; markets[turn] = savedBook; }
            };
        }
    }
}
