using System;
using System.Linq;

namespace BlackWhale.Shared
{
    /// <summary>
    /// [실험] 그래프 그리기 턴.
    ///
    /// 흐름 (기본 3턴)
    /// 1. 턴이 시작되면 '그래프 그리기' 단계(Seconds초). 모두 30일짜리 주가 그래프를 손으로 그린다.
    ///    시간 안에 못 그리면 서버가 대신 그럴듯한 그래프를 그려 준다.
    /// 2. 서버가 4장 중 1장, 6개 기업 중 1곳(BANK 제외)을 몰래 뽑는다. 그 기업의 이번 턴 실제 주가가 그 그림대로 움직인다.
    ///    그림의 모양은 그대로 두고 기업 성격(변동 폭)에 맞게 크기를 바꾸고, 하루하루 작은 흔들림을 더한다.
    /// 3. 정보 탐색부터 4장의 그림이 '누가 그렸는지 모르게' 모두에게 공개된다. 단, 1~VisibleDays(25)일만.
    ///    26~30일(hidden 구간) 결말은 그린 사람만 안다.
    /// 4. 공개 날짜·정보 구매로 "어느 기업이 어느 그림을 따라가는지" 맞히고, 실시간 매매로 수익을 낸다.
    ///    그린 사람은 결말을 알지만, 크게 사면 다른 사람이 따라온다(보유 현황은 모두에게 보인다).
    /// 5. 시장 공개 때 정답(어느 기업 = 누구의 그림)을 발표한다.
    ///
    /// 조정하려면 Turns, Seconds 값만 바꾸면 된다.
    /// </summary>
    public static class DrawRules
    {
        public const string Phase = "DRAW_GRAPH";
        public const string Submit = "SUBMIT_DRAWING";
        /// <summary>그리기 턴 번호(기본값). 비우면 꺼진다. 교환 턴과 겹치면 교환 턴이 우선.</summary>
        public static readonly int[] DefaultTurns = { 3 };
        public static int[] Turns = (int[])DefaultTurns.Clone();
        /// <summary>그리기 단계 길이(초).</summary>
        public const double Seconds = 25;
        /// <summary>그림 한 점의 범위: -Scale ~ +Scale (가운데 0 = 시작 가격).</summary>
        public const int Scale = 1000;
        public const int Days = 30;
        /// <summary>다른 사람에게 보이는 마지막 날. 그 뒤(26~30일)는 그린 사람만 안다.</summary>
        public const int VisibleDays = 25;
        /// <summary>게임 시작 턴. 녹화용 메뉴 'BlackWhale/그리기 턴 바로 보기'를 켜면 3턴부터.</summary>
        public static int StartTurn = 1;
        public const string PreviewPrefKey = "BlackWhale.DrawPreview";
        public static void UsePreview(bool on) { Turns = (int[])DefaultTurns.Clone(); StartTurn = on && DefaultTurns.Length > 0 ? DefaultTurns.Min() : 1; }
        public static bool IsDrawTurn(int turn) => Turns.Contains(turn) && !SwapRules.IsSwapTurn(turn);
        public static readonly string[] Labels = { "A", "B", "C", "D" };

        /// <summary>그림 크기(Scale)가 실제 주가에서 몇 bps인지. 기업 성격(평소 변동 폭)에 맞춘다.</summary>
        public static int RangeBps(string company)
        {
            switch (company)
            {
                case "FOOD": return 3000;
                case "AUTO": return 4500;
                case "AI": return 8000;
                case "SPACE": return 12000;
                case "BIO": return 10000;
                default: return 1000;
            }
        }

        /// <summary>올바른 그림인지: 31개(0~30일), 0일은 0, 모든 점이 ±Scale 안.</summary>
        public static bool IsValid(int[] points)
            => points != null && points.Length == Days + 1 && points[0] == 0 && points.All(p => p >= -Scale && p <= Scale);

        /// <summary>그림 → 실제 주가(0~30일, 0일 = 0 bps). 모양은 그대로, 크기는 기업에 맞게, 하루하루 작은 흔들림.</summary>
        public static int[] ToPath(int[] points, string company, int seed)
        {
            int range = RangeBps(company), noise = Math.Max(1, range / 30), maxStep = range * 6 / 10;
            var random = new Random(seed);
            var path = new int[Days + 1];
            for (int d = 1; d <= Days; d++)
            {
                int target = (int)Math.Round((double)points[d] * range / Scale) + random.Next(-noise, noise + 1);
                // 한 번에 세로로 뚝 떨어지게 그려도 하루 변동은 너무 크지 않게.
                path[d] = Math.Max(path[d - 1] - maxStep, Math.Min(path[d - 1] + maxStep, target));
            }
            return path;
        }

        /// <summary>봇·자동 그림. 몇 가지 그럴듯한 모양 중 하나에 크기·흔들림을 섞는다.</summary>
        public static int[] AutoDrawing(int seed)
        {
            var random = new Random(seed);
            int shape = random.Next(6);
            double amp = 0.45 + random.NextDouble() * 0.45, turnDay = 14 + random.Next(10);
            var points = new int[Days + 1];
            for (int d = 1; d <= Days; d++)
            {
                double t = d / (double)Days, v;
                switch (shape)
                {
                    case 0: v = d <= 25 ? t * 1.2 : 1.2 * 25 / Days - (d - 25) * 0.25; break;          // 오르다가 결말에 급락
                    case 1: v = -Math.Sin(Math.PI * t) * 0.9 + t * 0.4; break;                          // V자 반등
                    case 2: v = Math.Sin(Math.PI * t) * 0.9 - t * 0.3; break;                           // 산 모양
                    case 3: v = Math.Floor(d / 6.0) * 0.18; break;                                      // 계단식 상승
                    case 4: v = d < turnDay ? -t * 0.6 : -turnDay / Days * 0.6 + (d - turnDay) * 0.09; break; // 바닥 다지고 반등
                    default: v = Math.Sin(t * Math.PI * 2) * 0.6 + (d > 25 ? 0.5 : 0); break;          // 출렁이다 결말에 급등
                }
                v = v * amp + (random.NextDouble() - 0.5) * 0.08;
                points[d] = Math.Max(-Scale, Math.Min(Scale, (int)Math.Round(v * Scale)));
            }
            return points;
        }

        /// <summary>
        /// 아는 날(공개·구매 정보)이 그림과 얼마나 맞는지. 맞으면 true.
        /// known[d]는 d일 종가(bps), 모르면 null. 아는 날이 3일 미만이면 판단하지 않는다.
        /// </summary>
        public static bool Matches(int[] points, int?[] known, string company)
        {
            if (points == null || points.Length < 2 || known == null) return false;
            int range = RangeBps(company), count = 0; double error = 0;
            for (int d = 1; d <= Math.Min(Math.Min(Days, known.Length - 1), points.Length - 1); d++)
            {
                if (!known[d].HasValue) continue;
                double expected = (double)points[d] * range / Scale, diff = known[d].Value - expected;
                error += diff * diff; count++;
            }
            return count >= 3 && Math.Sqrt(error / count) <= range * 0.12;
        }

        /// <summary>
        /// 봇용: 아는 날이 어떤 그림과 맞으면, 모르는 날을 그 그림 값으로 채운다.
        /// 내 그림(30일 전부)을 먼저 보고, 없으면 공개된 그림(1~25일)을 본다. 맞는 그림이 없으면 그대로.
        /// </summary>
        public static int?[] WithDrawing(int?[] known, string company, int[] ownDrawing, DrawingCard[] cards)
        {
            if (known == null || company == "BANK") return known;
            var candidates = new[] { ownDrawing }.Concat((cards ?? new DrawingCard[0]).Select(c => c?.points)).Where(p => p != null && p.Length > 1);
            var match = candidates.FirstOrDefault(p => Matches(p, known, company));
            if (match == null) return known;
            var filled = (int?[])known.Clone();
            int range = RangeBps(company);
            for (int d = 1; d < Math.Min(filled.Length, match.Length); d++)
                if (!filled[d].HasValue) filled[d] = (int)Math.Round((double)match[d] * range / Scale);
            return filled;
        }

        /// <summary>남에게 보여 줄 부분(0~VisibleDays일).</summary>
        public static int[] VisiblePart(int[] points) => points == null ? new int[0] : points.Take(VisibleDays + 1).ToArray();

        public static DrawTurnState Copy(DrawTurnState s) => s == null ? null : new DrawTurnState {
            active = s.active, revealed = s.revealed, visibleDays = s.visibleDays,
            submittedIds = (string[])s.submittedIds?.Clone(),
            cards = s.cards?.Select(c => c == null ? null : new DrawingCard { label = c.label, points = (int[])c.points?.Clone() }).ToArray(),
            authorId = s.authorId, companyId = s.companyId, authorLabel = s.authorLabel, authorDrawing = (int[])s.authorDrawing?.Clone() };
    }

    /// <summary>[실험] 그리기 턴의 그림 한 장(누가 그렸는지는 없음). points는 0~VisibleDays일.</summary>
    [Serializable] public sealed class DrawingCard { public string label; public int[] points; }

    /// <summary>[실험] 그리기 턴 공개 상태. 정답(authorId·companyId·authorDrawing)은 시장 공개 때부터만 채워진다.</summary>
    [Serializable] public sealed class DrawTurnState
    {
        public bool active, revealed;
        public int visibleDays = DrawRules.VisibleDays;
        public string[] submittedIds;
        public DrawingCard[] cards;
        public string authorId, companyId, authorLabel;
        public int[] authorDrawing;
    }

    /// <summary>[실험] 그리기 턴을 지원하는 시장(B). GameRoom(A)이 단계를 넘긴다.</summary>
    public interface IDrawMarket
    {
        bool DrawingTurn { get; }
        void BeginDrawing();
        RuleResult SubmitDrawing(RequestContext context, int[] points);
        bool AllDrawingsSubmitted { get; }
        string[] DrawingSubmitters { get; }
        /// <summary>못 그린 사람은 자동 그림, 그다음 그림 1장·기업 1곳을 뽑아 주가에 적용.</summary>
        void CompleteDrawing();
        bool DrawingApplied { get; }
        DrawingCard[] DrawingCards { get; }
        int[] OwnDrawing(string playerId);
        string DrawAuthor { get; }
        string DrawCompany { get; }
        string DrawAuthorLabel { get; }
    }
}
