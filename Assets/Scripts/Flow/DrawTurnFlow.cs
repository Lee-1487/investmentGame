using System.Linq;
using BlackWhale.Shared;

namespace BlackWhale.Flow
{
    /// <summary>
    /// [실험] 그래프 그리기 턴 진행(A). 규칙은 <see cref="DrawRules"/>, 주가 적용은 시장(B)의 <see cref="IDrawMarket"/>.
    /// 그리기 턴: (증강 선택) → 그래프 그리기 → 정보 탐색 → 실시간 매매 → 시장 공개(정답 발표) → 결과
    /// </summary>
    public sealed partial class GameRoom
    {
        private IDrawMarket Draw => market as IDrawMarket;
        private bool DrawTurnActive => StockMode && Draw?.DrawingTurn == true;

        /// <summary>턴 시작 직후(시장이 새 턴을 연 다음) 호출. 그리기 턴이면 그림을 받기 시작한다.</summary>
        private void BeginDrawTurn()
        {
            if (StockMode && Draw != null && DrawRules.IsDrawTurn(turn)) Draw.BeginDrawing();
        }

        /// <summary>정보 탐색으로 가는 길목. 그리기 턴에서 아직 그림을 안 받았으면 그리기 단계부터.</summary>
        private void EnterInfoOrDraw(double now)
        {
            if (DrawTurnActive && !Draw.DrawingApplied) Enter(DrawRules.Phase, now, DrawRules.Seconds);
            else Enter(Protocol.Info, now, settings.InfoSeconds);
        }

        /// <summary>그리기 마감: 못 그린 사람은 자동 그림 → 1장·1기업 추첨 → 주가 적용 → 정보 탐색.</summary>
        private void CompleteDrawPhase(double now)
        {
            Draw.CompleteDrawing();
            Enter(Protocol.Info, now, settings.InfoSeconds);
            SendAllViews();
        }

        private CommandResult ExecuteDrawCommand(string player, Command command, double now)
        {
            if (phase != DrawRules.Phase || !DrawTurnActive) return CommandResult.Fail(command, "WRONG_PHASE");
            var points = command.payload?.drawing;
            if (points == null) return CommandResult.Fail(command, "INVALID_REQUEST");
            var result = Draw.SubmitDrawing(Context(player, command.requestId), points);
            if (!result.Success) return CommandResult.Fail(command, result.ErrorCode);
            if (Draw.AllDrawingsSubmitted) CompleteDrawPhase(now);
            else { PublishState(); SendView(player); }
            return Success(command);
        }

        private DrawTurnState DrawState()
        {
            if (!DrawTurnActive) return new DrawTurnState { active = false, submittedIds = new string[0], cards = new DrawingCard[0] };
            bool revealed = Draw.DrawingApplied && (phase == Protocol.Reveal || phase == Protocol.Result);
            return new DrawTurnState {
                active = true, revealed = revealed,
                submittedIds = Draw.DrawingSubmitters,
                cards = phase == DrawRules.Phase ? new DrawingCard[0] : Draw.DrawingCards,
                authorId = revealed ? Draw.DrawAuthor : null, companyId = revealed ? Draw.DrawCompany : null,
                authorLabel = revealed ? Draw.DrawAuthorLabel : null,
                authorDrawing = revealed ? Draw.OwnDrawing(Draw.DrawAuthor) : null };
        }

        /// <summary>내 그림은 나에게만. 그리기 단계에는 아직 바뀌기 전 주가가 새지 않게 차트 정보를 비운다.</summary>
        private void DecorateDrawView(string player, PlayerView view)
        {
            if (!DrawTurnActive || view == null) return;
            view.drawing = Draw.OwnDrawing(player);
            if (phase != DrawRules.Phase || view.companies == null) return;
            foreach (var company in view.companies.Where(c => c != null))
            {
                company.visibleWindows = new VisibleInformationWindow[0];
                company.visibleBundles = new VisibleBundle[0];
            }
        }

        /// <summary>녹화용 시작 턴: 그리기 미리 보기가 켜져 있으면 그쪽, 아니면 교환 미리 보기.</summary>
        private static int PreviewStartTurn => DrawRules.StartTurn > 1 ? DrawRules.StartTurn : SwapRules.StartTurn;
    }
}
