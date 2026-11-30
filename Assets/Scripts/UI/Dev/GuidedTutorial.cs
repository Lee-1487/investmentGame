using System;
using System.Collections.Generic;
using System.Linq;
using BlackWhale.Flow;
using BlackWhale.Rules;
using BlackWhale.Rules.Information;
using BlackWhale.Shared;
using BlackWhale.UI.State;
using BlackWhale.UI.View;
using UnityEngine;
using UnityEngine.UI;

namespace BlackWhale.UI.Dev
{
    // A private in-memory game using the production room, rules, controller and TabletView.
    // No socket, multiplayer session, or developer-mode controls are created.
    public sealed class GuidedTutorial : MonoBehaviour
    {
        private sealed class Clock : IServerClock { public double Seconds { get; set; } }
        private sealed class Lesson
        {
            public string Title, Text;
            public Func<RectTransform> Target;
            public Func<bool> Done;
            public Action Enter;
            public float Speed;
            public bool RequiresZoom;
        }
        private LocalRoomHost host;
        private MarketService market;
        private readonly List<LocalGameClient> actors = new List<LocalGameClient>();
        private readonly HashSet<string> peerActions = new HashSet<string>();
        private readonly List<Lesson> lessons = new List<Lesson>();
        private Clock clock;
        private GameClientController controller;
        private TabletView view;
        private TutorialPanel coach;
        private Action onClose;
        private RectTransform parent;
        private int sequence, step, startingCoins;
        private string initialCandidate;
        private string recoveryName = "";
        private Button observed;
        private bool clicked, stopped, recovering;
        public int Step => step;
        public int LessonCount => lessons.Count;
        public bool IsRecovering => recovering;
        public GameClientController Controller => controller;
        public GameRoom Room => host?.Room;
        public TutorialPanel Coach => coach;

        public static GuidedTutorial StartTutorial(RectTransform parent, Action onClose)
        {
            var root = UiKit.Panel(parent, "GuidedTutorial", Palette.Background, raycast: true).rectTransform; UiKit.Stretch(root);
            var tutorial = root.gameObject.AddComponent<GuidedTutorial>(); tutorial.parent = parent; tutorial.onClose = onClose;
            tutorial.Begin(root); return tutorial;
        }
        private void Begin(RectTransform root)
        {
            clock = new Clock();
            market = MarketService.CreateStockSystem(7741);
            host = new LocalRoomHost(market, new SharedInformationService(market, randomSeed: 17), settings: new GameSettings(60, 1, 20, false), clock: clock);
            for (int i = 0; i < 4; i++) actors.Add(host.Join(i == 0 ? "나" : "연습 참가자 " + i));
            controller = new GameClientController(actors[0]); host.Pump();
            for (int i = 0; i < 4; i++) Send(i, "SET_READY", new CommandPayload { ready = true });
            Send(0, "START_GAME"); host.Pump();
            view = TabletView.Create(root, controller, timeSource: () => (float)clock.Seconds);
            coach = TutorialPanel.Create(root, Close, Restart);
            BuildLessons(); SetLesson(0);
        }
        private string Phase => host.Room.Snapshot().phase;
        private PortfolioState Portfolio => controller.Store.View?.portfolio;
        private int Shares(string company) => Portfolio?.holdings?.FirstOrDefault(h => h.companyId == company)?.activeShares ?? 0;
        private RectTransform Find(string name) => view.Root.GetComponentsInChildren<RectTransform>().FirstOrDefault(t => t.name == name);
        private RectTransform Within(string parentName, string name) => Find(parentName)?.GetComponentsInChildren<RectTransform>().FirstOrDefault(t => t.name == name);
        private RectTransform First(string prefix) => view.Root.GetComponentsInChildren<Button>().FirstOrDefault(b => b.name.StartsWith(prefix, StringComparison.Ordinal))?.transform as RectTransform;
        private RectTransform Chart(string card) => Find(card)?.GetComponentInChildren<BarChartGraphic>()?.rectTransform;
        private bool ZoomOpen => Find("ZoomCompanyPanel") != null;
        private RectTransform RecoveryTarget()
        {
            var target = lessons[step].Target?.Invoke();
            var zoom = Find("ZoomCompanyPanel");
            if (target == null && zoom == null && lessons[step].RequiresZoom) return Within("Card_AI", "Expand_AI");
            if (zoom != null && (target == null || !target.IsChildOf(zoom))) return Find("ShrinkChart");
            var modal = Find("LiveGameScreen");
            if (modal != null && Phase != Protocol.Result && Phase != Protocol.Ended
                && (target == null || !target.IsChildOf(modal))) return Find("CloseGameScreen");
            return null;
        }
        private RectTransform GuideTarget() => RecoveryTarget() ?? lessons[step].Target?.Invoke();
        private void RefreshGuide()
        {
            var lesson = lessons[step]; var recovery = RecoveryTarget();
            recovering = recovery != null;
            recoveryName = recovery?.name ?? "";
            bool zoom = recovery != null && recovery.name == "ShrinkChart";
            bool reopen = recovery != null && recovery.name == "Expand_AI";
            coach.Show(step, lessons.Count, recovering ? "현재 화면에서 돌아가기" : lesson.Title,
                recovering ? reopen
                    ? "현재 실습은 확대 차트 안에서 진행합니다. AI의 <b>‘확대하기’</b>를 눌러 다시 열면 진행 상태를 유지한 채 이어갈 수 있습니다."
                    : zoom
                    ? "확대 차트에서는 현재 단계에 필요한 버튼이 보이지 않습니다. <b>‘축소하기’</b>를 눌러 돌아오세요. 진행한 실습은 유지되고, 원래 안내를 이어갑니다."
                    : "증강·상세 화면이 열려 있습니다. <b>‘게임 화면으로’</b>를 눌러 돌아오면 현재 연습을 이어갈 수 있습니다."
                : lesson.Text, GuideTarget, recovering || lesson.Done != null, Advance,
                step == lessons.Count - 1 ? "마치기" : "다음");
        }
        private void Add(string title, string text, Func<RectTransform> target, Func<bool> done = null, Action enter = null, float speed = 0, bool requiresZoom = false)
            => lessons.Add(new Lesson { Title = title, Text = text, Target = target, Done = done, Enter = enter, Speed = speed, RequiresZoom = requiresZoom });
        private void BuildLessons()
        {
            Add("실제 한 라운드 시작", "지금부터 실제 게임 화면에서 <b>1라운드</b>를 진행합니다.\n<color=#D9C7A0>증강 → 정보 탐색 → 실시간 매매 → 시장 공개 → 결과</color> 순서입니다. 본 게임은 총 6라운드이며, 이 연습은 한 라운드만 진행합니다.", () => Find("TurnBox"));
            Add("증강 카드 읽기", "카드 위 분류와 설명을 확인하세요. <color=#D9C7A0>(위험)</color>은 투자 한도, <color=#D9C7A0>(장기)</color>는 보유 조건, <color=#D9C7A0>(분산)</color>은 손실 대응과 관련됩니다. 1·4라운드에 선택하며 항상 <b>1개만</b> 보유합니다.", () => First("ChooseAugment_")?.parent as RectTransform);
            Add("다시 뽑기", "이 카드의 ‘다시 뽑기’를 눌러보세요. 각 카드마다 <b>한 번만</b> 바꿀 수 있으며 다른 두 후보는 유지됩니다. 최대 6개 후보를 보고 최종 하나를 선택합니다. <color=#CC9966>이전 후보로 되돌릴 수 없습니다.</color>", () => First("RerollAugment_"),
                () => Portfolio?.candidates?[0] != initialCandidate, () => initialCandidate = Portfolio.candidates[0]);
            Add("이 증강 선택", "가리키는 <b>‘이 증강 선택’</b>을 눌러 실제로 획득해 보세요. 선택하면 정보 탐색으로 넘어갑니다. <color=#CC9966>4라운드에 새 증강을 고르면 기존 증강은 사라집니다.</color>", () => First("ChooseAugment_"), () => Phase == Protocol.Info);
            Add("정보 탐색은 60초", "이 타이머가 단계의 남은 시간입니다. 정보 탐색은 <b>60초</b>이며, 전원이 ‘완료’를 누르면 일찍 끝납니다. 튜토리얼에서는 설명을 읽는 동안 <color=#D9C7A0>연습 시간이 멈춥니다.</color>", () => Find("Timer"));
            Add("일봉 그래프의 원리", "가로축은 날짜, 세로축은 <b>0일차 대비 수익률</b>입니다. <color=#FF8888>빨간 봉은 전날보다 상승</color>, <color=#8888FF>파란 봉은 하락</color>입니다. <color=#666666>음영 칸은 아직 모르는 날짜</color>입니다.", () => Chart("Card_AI"));
            Add("정보와 코인", "공개된 날짜는 모두가 볼 수 있지만, <b>코인으로 산 추가 정보는 나만 봅니다.</b> 새 정보 하루는 <color=#D9C7A0>1코인</color>입니다. 투자 자산과 코인은 <b>별도</b>이며 정보 구매로 투자 원금이 줄어들지 않습니다.", () => Find("HeaderCoinBadge"));
            Add("차트 확대하기", "AI 카드의 <b>‘확대하기’</b>를 눌러보세요. 같은 실제 차트를 크게 보면서 일별 값과 정보 구매 버튼을 확인할 수 있습니다.", () => Within("Card_AI", "Expand_AI"), () => ZoomOpen);
            Add("확대 차트와 HIDDEN", "봉이나 날짜에 마우스를 올리면 해당 날짜의 값을 확인할 수 있습니다. <color=#CC9966><b>26~30일은 HIDDEN으로 미리 구매할 수 없습니다.</b></color> BANK 차트는 전체 공개됩니다.", () => Find("ZoomChart_AI"), requiresZoom: true);
            Add("실제 정보 구매", "<b>‘랜덤 1일 · 1코인’</b>을 눌러보세요. 이 기업의 구매 가능한 미공개 날짜 중 <b>하루가 무작위로 공개</b>되고 코인이 1개 줄어듭니다. <color=#CC9966>차트에서 원하는 날짜를 선택해 사는 방식은 아닙니다.</color>", () => Within("ZoomCompanyPanel", "ConfirmInformationWindow"),
                () => controller.Store.View.coins < startingCoins, () => startingCoins = controller.Store.View.coins, requiresZoom: true);
            Add("참고 구간 예약", "차트를 클릭하거나 드래그하면 날짜 구간을 표시할 수 있고 ‘예약하기’로 <b>참고 구간을 저장</b>합니다. <color=#CC9966>자동 매수·매도 주문은 아닙니다.</color> 실제 거래는 매매 단계의 버튼으로 실행합니다.", () => Within("ZoomCompanyPanel", "ReserveRange"), requiresZoom: true);
            Add("원래 화면으로", "<b>‘축소하기’</b>를 눌러 기업 목록으로 돌아가세요. 매매 화면에서 확대했다면 매매 화면으로 돌아가는 버튼입니다.", () => Find("ShrinkChart"), () => !ZoomOpen);
            Add("정보 탐색 완료", "이제 오른쪽 <b>‘완료’</b>를 눌러보세요. 다른 참가자들도 완료하면 실시간 매매가 시작됩니다. <color=#CC9966>매매가 시작된 뒤에는 정보를 추가 구매할 수 없습니다.</color>", () => Find("PhaseComplete"), () => Phase == Protocol.Investment);
            Add("모두 동시에 거래", "현재 일차와 총 보유량을 확인하세요. <b>1~30일 동안 모두 동시에 거래합니다.</b> 기본 하루 2초, 총 60초이며, <color=#D9C7A0>기업을 한 명씩 골라가는 별도 차례는 없습니다.</color>", () => Find("StockPurchaseSummary"));
            Add("보유량과 잔여 물량", "기업 카드에는 내 보유량과 시장 잔여 주식이 표시됩니다. 기본 기업당 <color=#D9C7A0>개인 한도 10주</color>, 시장 전체 <color=#D9C7A0>20주</color>, 주식·예금 합계 <color=#D9C7A0>30칸</color>입니다. 증강에 따라 개인 한도가 달라집니다.", () => Find("ShareCard_AI"));
            Add("주문 수량 바꾸기", "AI의 <b>‘+’</b>를 한 번 눌러 주문 수량을 늘려보세요. <color=#CC9966>+와 −는 수량만 바꾸며 아직 거래하지 않습니다.</color> 카드 아래 <b>‘주문 N주’</b>가 한 번에 거래할 수량입니다.", () => Find("LiveOrder_AI_5"), () => clicked);
            Add("실제 매수", "AI의 <b>‘매수’</b>를 눌러보세요. 표시된 수량을 실제 연습 계좌에 매수합니다. <color=#D9C7A0>‘모두 매수’는 지금 살 수 있는 최대 수량</color>을 삽니다.", () => Find("LiveOrder_AI_1"), () => Shares("AI") > 0);
            Add("보유한 날의 변동", "이제 실제 시간이 흐릅니다. <b>2초마다 하루가 마감</b>되며 차트와 총자산이 바뀝니다. 보유한 날의 변동 %p가 반영되므로 수익이 나거나 손실이 날 수 있습니다. <color=#D9C7A0>실선은 매수</color>, 점선은 매도 표시입니다.", () => Chart("ShareCard_AI"), () => Portfolio.processedDay >= 2, speed: 1);
            Add("실제 매도", "AI의 <b>‘모두 매도’</b>를 눌러보세요. 해당 기업만 전량 매도하고 다른 기업은 유지됩니다. ‘매도’는 주문 수량만 팝니다. <color=#D9C7A0>매도하면 보유 칸과 시장 잔여 물량이 다시 늘어납니다.</color>", () => Find("LiveOrder_AI_3"), () => Shares("AI") == 0);
            Add("현금과 BANK 예금", "BANK의 <b>‘모두 매수’</b>를 눌러 빈 칸을 예금해 보세요. 아무것도 사지 않은 칸은 <b>현금 대기 상태</b>입니다. <color=#CC9966>BANK 수익은 BANK를 직접 매수한 칸에서만 발생합니다.</color>", () => Find("LiveOrder_BANK_0"), () => Shares("BANK") > 0);
            Add("30일차까지 진행", "30일차가 마감되면 <b>자동으로 시장을 공개</b>합니다. <color=#CC9966>‘실시간 매매 중’은 상태 표시이며 조기 마감 버튼이 아닙니다.</color> 남은 날짜는 연습에서 6배속으로 진행합니다.", () => Find("Timer"), () => Phase == Protocol.Reveal, speed: 6);
            Add("전체 시장 공개", "이제 <color=#D9C7A0>HIDDEN을 포함한 전체 차트가 공개</color>되었습니다. 참가자 색상별 매수·매도 구간을 비교하세요. 공개 단계에서는 새 거래를 할 수 없고, <color=#CC9966>차트 구간 수익률은 증강 적용 전 값</color>입니다.", () => Chart("Card_AI"));
            Add("증강 진행도 · 적용 확인", "왼쪽 '내 증강' 칸에서 <b>원형 게이지와 체크(✓)</b>를 확인하세요. 매매·시장 공개·정산 중에도 <color=#D9C7A0>현재 증강의 조건 달성률</color>과 <color=#3291FF>실제 효과 적용 여부(✓)</color>를 바로 볼 수 있습니다.", () => Find("AugmentList"));
            Add("공개 결과 확인 완료", "오른쪽 <b>‘완료’</b>를 누르면 실제 정산으로 넘어갑니다. 전원이 완료하거나 <b>10초</b>가 지나면 정산합니다. 설명을 읽는 동안은 <color=#D9C7A0>연습 타이머가 멈춰 있습니다.</color>", () => Find("PhaseComplete"), () => Phase == Protocol.Result);
            Add("이번 라운드 정산", "실제 보유한 날의 일별 변동과 증강을 적용한 <b>최종 손익</b>입니다. 차트가 +20%에서 +25%로 움직였다면 그날의 변동은 <color=#D9C7A0>+5%p</color>입니다. 투자한 칸의 배정 금액에 적용합니다.", () => Find("LiveFeatureContent"));
            Add("라운드 마무리", "<b>‘정산 확인 · 완료’</b>를 눌러보세요. 정산된 자산을 다음 라운드로 넘기고 <color=#CC9966>보유 주식·예금은 초기화</color>합니다. <b>4라운드</b>에는 증강 교체, <b>5라운드</b>에는 계좌 교환 턴이 있습니다.", () => Find("CompleteResult"), () => Phase == Protocol.Ended);
            Add("한 라운드 연습 완료", "실제 게임과 같은 화면과 계산으로 <b>한 라운드를 마쳤습니다!</b> 본 게임은 <color=#D9C7A0>6라운드 종료 후 총자산으로 순위</color>를 결정합니다. ‘마치기’를 누르면 방 생성 전 화면으로 돌아갑니다.", () => Find("LiveFeatureContent"));
        }
        private void SetLesson(int index)
        {
            step = index; clicked = false; observed = null; lessons[step].Enter?.Invoke();
            RefreshGuide();
        }
        private void Advance() { if (step == lessons.Count - 1) Close(); else SetLesson(step + 1); }
        private void Update()
        {
            if (stopped || host == null) return;
            // An intended screen change (e.g. the lesson's Expand action) completes
            // its lesson before it can be mistaken for an unrelated overlay.
            if (!recovering && lessons[step].Done?.Invoke() == true) { Advance(); return; }
            string currentRecovery = RecoveryTarget()?.name ?? "";
            if (currentRecovery != recoveryName) { observed = null; RefreshGuide(); }
            if (!recovering) clock.Seconds += Time.unscaledDeltaTime * lessons[step].Speed;
            host.Pump(); CompletePeers(); host.Pump();
            var button = recovering ? null : lessons[step].Target?.Invoke()?.GetComponent<Button>();
            if (button != null && button != observed) {
                observed = button; int expected = step;
                button.onClick.AddListener(() => { if (!stopped && step == expected) clicked = true; });
            }
            if (!recovering && lessons[step].Done?.Invoke() == true) Advance();
        }
        private void CompletePeers()
        {
            string phase = Phase;
            for (int i = 1; i < 4; i++) {
                string key = phase + ":" + i;
                if (peerActions.Contains(key)) continue;
                if (phase == StockRules.AugmentPhase) Send(i, StockRules.Choose, new CommandPayload { augmentId = market.GetPortfolio("P" + (i + 1)).candidates[0] });
                else if (phase == Protocol.Info || phase == Protocol.Reveal || phase == Protocol.Result) Send(i, "COMPLETE_PHASE");
                else continue;
                peerActions.Add(key);
            }
        }
        private void Send(int actor, string type, CommandPayload payload = null)
            => actors[actor].SendCommand(new Command { type = type, requestId = "tutorial-" + (++sequence), turn = host.Room.Snapshot().turn, payload = payload });
        public void Close()
        {
            if (stopped) return; stopped = true; Cleanup(); gameObject.SetActive(false); Destroy(gameObject); onClose?.Invoke();
        }
        private void Restart()
        {
            var container = parent; var callback = onClose;
            stopped = true; Cleanup(); gameObject.SetActive(false); Destroy(gameObject);
            var replacement = StartTutorial(container, callback);
            Restarted?.Invoke(replacement);
        }
        public event Action<GuidedTutorial> Restarted;
        private void Cleanup() { controller?.Dispose(); controller = null; host?.Dispose(); host = null; }
        private void OnDestroy() { Cleanup(); }
    }
}
