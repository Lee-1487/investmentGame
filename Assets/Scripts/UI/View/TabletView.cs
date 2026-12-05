// 태블릿형 게임 화면(REQ-018). 배치는 팀 스케치 기준:
//  - 위 가장자리: 없음(아이템이 기획에서 빠져 상점 열기를 제거)
//  - 왼쪽 가장자리: 매수 창으로 넘김 / 오른쪽 가장자리: 정보 구매 창으로 넘김
//  - 튜토리얼은 방 생성 전 화면에서 실행
//  - 상단 중앙: 전광판 주요 알림(5초 표시 후 사라짐)
//  - 왼쪽 열: 1~4등 칸. 마우스를 올리면 그 플레이어의 이번 턴 수익률·누적 손익·추이(주변 암전)
//  - 상단 오른쪽: 남은 시간 / 오른쪽: 완료 버튼 / 오른쪽 아래: 내 능력 상태 카드
// 화면은 저장소(ClientStateStore) 값만 표시하고, 버튼은 GameClientController로 의도만 보낸다.
using System;
using System.Collections.Generic;
using System.Linq;
using BlackWhale.Shared;
using BlackWhale.UI.Presentation;
using BlackWhale.UI.State;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BlackWhale.UI.View
{
    public sealed class TabletView : MonoBehaviour
    {
        private const float EdgeSize = 34f;
        private const float BannerSeconds = 5f;
        private const float LeftEdge = 164f; // 왼쪽 플레이어 열 오른쪽 끝(창 내용이 시작하는 x)

        private GameClientController _c;
        private LobbyActions _lobby;
        private ProgressionPanel _features;
        private Text _abilityLabel, _abilityTitle;
        private ClientStateStore Store => _c.Store;

        public RectTransform Root { get; private set; }
        public RectTransform ScreenRect { get; private set; }
        public Func<float> TimeSource;
        private float UiTime => TimeSource?.Invoke() ?? Time.realtimeSinceStartup;

        // 페이지
        private RectTransform _pager;
        private RectTransform _pageViewport, _rightColumn, _timerBox, _ownAugmentPanel;
        private float _pageT, _pageTarget;
        private Button _augmentBack;
        private InvestmentPage _investmentPage;
        private InfoPurchasePage _infoPage;
        private Text _pageHint;

        // 전광판
        private CanvasGroup _bannerGroup;
        private Text _bannerText;
        private Image _bannerLine, _turnNoticeLine;
        private RectTransform _augmentList;
        private string _augmentKey;

        /// <summary>글자 폭만큼의 밑줄을 영역 아래 가운데에 맞춘다.</summary>
        private static void FitUnderline(Image line, Text text)
        {
            if (line == null || text == null) return;
            var rt = line.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0); rt.pivot = new Vector2(0.5f, 0);
            float max = ((RectTransform)line.transform.parent).rect.width - 24f;
            float w = text.preferredWidth;
            rt.sizeDelta = new Vector2(Mathf.Clamp(w, 8f, max > 8f ? max : w), 1.5f);
            rt.anchoredPosition = new Vector2(0, 2f);
        }
        /// <summary>도트 테마: 알림 글자 크기에 맞춰 자주색 상자(테두리 포함)를 가운데에 맞춘다.</summary>
        private static void FitBox(RectTransform box, Text text, float minWidth = 120f)
        {
            if (box == null || text == null) return;
            float max = ((RectTransform)box.parent).rect.width;
            float w = Mathf.Clamp(text.preferredWidth + 48f, minWidth, max > minWidth ? max : minWidth);
            box.anchorMin = box.anchorMax = new Vector2(0.5f, 0.5f); box.pivot = new Vector2(0.5f, 0.5f);
            box.anchoredPosition = Vector2.zero;
            box.sizeDelta = new Vector2(w, Mathf.Max(40f, text.preferredHeight + 18f));
        }

        /// <summary>도트 테마 패널: 황토 테두리 + 갈색 바탕(테두리 두께 2px). 반환 = 안쪽.</summary>
        internal static RectTransform PixelPanel(Transform parent, string name, Color border, Color fill, out Image frame, bool raycast = false)
        {
            frame = UiKit.Panel(parent, name, border, rounded: true, raycast: raycast);
            var body = UiKit.Panel(frame.transform, "Fill", fill, rounded: true);
            UiKit.Stretch(body.rectTransform, 2, 2, 2, 2);
            return body.rectTransform;
        }
        private RectTransform _bannerBox, _turnNoticeBox;
        private Image _timerBar;
        private float _timerMax; private string _timerKey;
        private int _lastTimerSecond = -1;
        private readonly Queue<string> _bannerQueue = new Queue<string>();
        // [실험] 교환 턴 안내 띠: 일반 전광판이 비어 있을 때 같은 자리에 항상 보인다.
        private CanvasGroup _swapGroup;
        private Text _swapText;
        private Image _swapLine;
        private const string SwapColor = "#FF6B6B";
        private float _bannerLeft;

        // 순위
        private readonly List<RankSlot> _slots = new List<RankSlot>();
        private Text _turnLabel;

        // 타이머
        private readonly PhaseClock _clock = new PhaseClock();
        private UrgencyEdges _urgency;
        private readonly Dictionary<string, long> _fxAssets = new Dictionary<string, long>(); // 정산 연출용 직전 총자산
        private readonly Dictionary<string, int> _fxRanks = new Dictionary<string, int>();    // 역전 판단용 직전 순위
        private string _clockKey = "";
        private PublicState _renderedPublic;
        private PlayerView _renderedView;
        private int _viewRefreshTurn;
        private float _missingViewSince = -1;
        private Text _timerText;
        private RectTransform _turnHighlight, _turnNotice;
        private Text _turnNoticeText;
        private Image _turnNoticeBackground;
        private string _lastPublicSelector = "";
        // [실험] 풀베팅 알림: 이번 턴에 본 레버리지·청산 수, 일차 알림 대신 보여 줄 남은 횟수
        private string _leverageKey = "";
        private int _lastLeverageCount, _lastLiquidationCount, _leverageAlertDays;
        private string _leverageAlert = "";
        private Button _doneButton;
        private Button _developerTimer, _developerPrevious, _developerReset;
        private Button _pauseButton;
        private RectTransform _pauseOverlay;

        // 오버레이
        private Image _dim;
        private RectTransform _popup;
        private string _popupPlayerId;
        private RectTransform _popupAnchor;

        // 알림 감지용 이전 값
        private string _lastPhaseKey = "";
        private int? _lastDay;
        private int _lastCoins = -1;
        private int _lastActiveShares = -1;
        private int _lastMoneyDay = -1;
        private long _lastMoneyTotal;     // 실시간 매매: 마지막으로 돈 효과를 계산한 일차
        private RectTransform _edgeFxLayer; // 화면 가장자리까지 덮는 효과층(손실 시 빨간 가장자리)
        private bool _lastLocked;
        private int _lastBoardTurn = -1;
        private string _lastSelector = "";

        public static TabletView Create(RectTransform parent, GameClientController controller, LobbyActions lobby = null, Func<float> timeSource = null)
        {
            var root = UiKit.Rect(parent, "TabletView");
            UiKit.Stretch(root);
            var view = root.gameObject.AddComponent<TabletView>();
            view._lobby = lobby;
            view.TimeSource = timeSource;
            view.Init(root, controller);
            return view;
        }

        private void Init(RectTransform root, GameClientController controller)
        {
            _c = controller;
            Root = root;
            Build();
            Store.Changed += Refresh;
            Store.ErrorReceived += OnError;
            Store.AutomaticActionReceived += OnAutomatic;
            Refresh();
        }

        private void OnDestroy()
        {
            if (_c == null) return;
            Store.Changed -= Refresh;
            Store.ErrorReceived -= OnError;
            Store.AutomaticActionReceived -= OnAutomatic;
        }

        // ------------------------------------------------------------------
        // 구성
        // ------------------------------------------------------------------

        private void Build()
        {
            var bg = UiKit.Panel(Root, "Background", Palette.Background);
            UiKit.Stretch(bg.rectTransform);
            PixelBackdrop.Create(bg.transform); // 도트 글리치 배경 효과
            PixelClickSparks.Attach(Root);      // 클릭할 때 도트 파편

            BuildEdges();

            var bezel = UiKit.Panel(Root, "Bezel", Color.clear, rounded: true); // 도트 테마: 바탕 효과가 보이게 투명
            UiKit.Stretch(bezel.rectTransform, EdgeSize + 8, EdgeSize + 4, EdgeSize + 8, EdgeSize + 4);
            var screen = UiKit.Panel(bezel.transform, "Screen", Color.clear, rounded: true);
            UiKit.Stretch(screen.rectTransform, 12, 12, 12, 12);
            ScreenRect = screen.rectTransform;

            BuildRankColumn();
            BuildPages();
            BuildRightColumn();
            BuildTimer();
            BuildBanner();
            BuildSwapRibbon();
            BuildDrawButton();
            _urgency = null; // 주변 테두리 효과(마감 10초 전 붉은 가장자리)는 쓰지 않음
            BuildOverlays();
            BuildTurnIndicator();
            _features = ProgressionPanel.Create(Root, _c, _lobby);
            BuildPauseControls();
            if (_lobby?.Leave != null)
            {
                var leave = UiKit.Button(Root, "방 나가기", 12, Palette.Card, Palette.Text, _lobby.Leave);
                leave.name = "LeaveRoom";
                UiKit.Place((RectTransform)leave.transform, Vector2.zero, Vector2.zero, new Vector2(42, 2), new Vector2(100, 30));
            }
            // 결과 발표·정산 카드·역전 연출 전용 맨 위 레이어.
            // 결과 단계에서는 '전광판' 창(ProgressionPanel)이 자동으로 열려 화면 전체를 덮기 때문에, 연출을 화면(Screen) 안에 그리면 그 창 뒤에 가려진다.
            _fxLayer = UiKit.Rect(Root, "ResultFxLayer");
            UiKit.Stretch(_fxLayer, EdgeSize + 20, EdgeSize + 16, EdgeSize + 20, EdgeSize + 16);
        }

        private RectTransform _fxLayer;
        /// <summary>연출을 그릴 곳: 항상 모든 창보다 위(맨 마지막 자식).</summary>
        /// <summary>화면 가장자리까지 꽉 차는 효과층(띠가 양옆에서 끊기지 않게).</summary>
        private RectTransform FullFxLayer
        {
            get
            {
                if (_edgeFxLayer == null) { _edgeFxLayer = UiKit.Rect(Root, "EdgeFxLayer"); UiKit.Stretch(_edgeFxLayer); }
                _edgeFxLayer.SetAsLastSibling();
                return _edgeFxLayer;
            }
        }

        private RectTransform FxLayer
        {
            get
            {
                if (_fxLayer == null) return ScreenRect;
                _fxLayer.SetAsLastSibling();
                return _fxLayer;
            }
        }

        /// <summary>
        /// 실시간 매매 중 하루가 지날 때마다, 서버가 계산한 내 계좌 평가액이 늘었는지 줄었는지 보고 효과를 낸다.
        /// (매수가가 '산 날 봉의 종가'라서 산 날의 봉은 손익이 없으므로, 봉 색이 아니라 실제 평가액을 비교한다.)
        /// </summary>
        private void DetectMoneyChange(PublicState s, PlayerView v)
        {
            if (s == null || !s.stockSystem || s.phase != Protocol.Investment || v.portfolio?.holdings == null) { _lastMoneyDay = -1; return; }
            int day = v.portfolio.processedDay;
            long total = s.liveAssets?.FirstOrDefault(a => a.playerId == SwapRules.ActingAccount(s, _c.LocalPlayerId))?.totalAssets ?? 0;
            if (_lastMoneyDay < 0 || day <= _lastMoneyDay) { if (_lastMoneyDay < 0 || day < _lastMoneyDay) _lastMoneyTotal = total; _lastMoneyDay = day; return; }
            long delta = total - _lastMoneyTotal;
            _lastMoneyTotal = total;
            _lastMoneyDay = day;
            if (delta > 0) MoneyFx.Gain(FxLayer);
            else if (delta < 0)
            {
                MoneyFx.Loss(FullFxLayer, ScreenRect); // 바탕은 두고 화면 내용만 흔들림(가장자리에 기본 배경이 비치지 않게)
            }
        }

        private void BuildEdges()
        {
            Edge("Edge_Left", 0, 0, 0, 1, new Vector2(0, EdgeSize), new Vector2(EdgeSize, -EdgeSize), "매수 창으로", () => ShowPage(0));
            Edge("Edge_Right", 1, 0, 1, 1, new Vector2(-EdgeSize, EdgeSize), new Vector2(0, -EdgeSize), "정보 구매 창으로", () => ShowPage(1));
        }

        private void BuildPauseControls()
        {
            _pauseOverlay = UiKit.Panel(Root, "GamePausedOverlay", new Color(0f, 0f, 0f, .85f), raycast: true).rectTransform;
            UiKit.Stretch(_pauseOverlay, 42, 40, 42, 40);
            var boxFrame = UiKit.Panel(_pauseOverlay, "PauseMessage", Palette.CardBorder, rounded: true).rectTransform;
            UiKit.Place(boxFrame, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(480, 180));
            var box = UiKit.Panel(boxFrame, "Fill", Palette.Card, rounded: true).rectTransform; UiKit.Stretch(box, 2, 2, 2, 2);
            var message = UiKit.Label(box, "<b>게임 일시정지</b>\n\n모든 참가자의 타이머와 게임 진행이 멈췄습니다.\n방장이 재개하면 이어서 진행합니다.", 17, Palette.Text);
            UiKit.Stretch(message.rectTransform, 16, 12, 16, 60);
            if (_c.IsHost && _lobby?.SetPaused != null)
            {
                var resume = UiKit.Button(box, "게임 재개", 15, Palette.Accent, Color.white, () => _lobby.SetPaused(false));
                resume.name = "ResumeGame";
                UiKit.Place((RectTransform)resume.transform, new Vector2(.5f, 0), new Vector2(.5f, 0), new Vector2(0, 14), new Vector2(160, 34));
                _pauseButton = UiKit.Button(Root, "일시정지", 12, Palette.Card, Palette.Text, () => _lobby.SetPaused(!Store.Public.paused));
                _pauseButton.name = "PauseGame";
                UiKit.Place((RectTransform)_pauseButton.transform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(42, -3), new Vector2(100, 30));
            }
            _pauseOverlay.gameObject.SetActive(false);
        }

        private void Edge(string name, float aMinX, float aMinY, float aMaxX, float aMaxY,
            Vector2 offMin, Vector2 offMax, string purpose, System.Action onClick)
        {
            // 보이지 않는 클릭 영역. 색은 투명(알파 0)이지만 raycastTarget이 켜져 있어 클릭을 받는다.
            var img = UiKit.Panel(Root, name, Color.clear, raycast: true);
            var rt = img.rectTransform;
            rt.anchorMin = new Vector2(aMinX, aMinY);
            rt.anchorMax = new Vector2(aMaxX, aMaxY);
            rt.offsetMin = offMin;
            rt.offsetMax = offMax;
            UiKit.Click(img.gameObject, onClick);
        }

        private void BuildRankColumn()
        {
            var col = UiKit.Rect(ScreenRect, "RankColumn");
            col.anchorMin = new Vector2(0, 0);
            col.anchorMax = new Vector2(0, 1);
            col.pivot = new Vector2(0, 1);
            col.offsetMin = new Vector2(12, 12);
            col.offsetMax = new Vector2(152, -12); // 도트 테마: 레퍼런스처럼 넓은 플레이어 칸

            // 턴 표시: 베이지 상자 + 진한 갈색 굵은 글자(도트 테마)
            var turnInner = PixelPanel(col, "TurnBox", new Color32(0x5A, 0x43, 0x26, 0xFF), Palette.Accent, out var turnFrame);
            UiKit.Place(turnFrame.rectTransform, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -2), new Vector2(140, 56));
            turnInner.GetComponent<Image>().sprite = UiKit.PixelBevel;
            _turnLabel = UiKit.Label(turnInner, "", 15, Palette.OnAccent, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiKit.Stretch(_turnLabel.rectTransform, 2, 2, 2, 4);

            for (int i = 0; i < 4; i++)
            {
                var slot = new RankSlot(col, i, this);
                _slots.Add(slot);
            }

            var sep = UiKit.Panel(ScreenRect, "Separator", Color.clear); // 도트 테마: 구분선 없음(칸마다 테두리)
            sep.rectTransform.anchorMin = new Vector2(0, 0);
            sep.rectTransform.anchorMax = new Vector2(0, 1);
            sep.rectTransform.offsetMin = new Vector2(158, 16);
            sep.rectTransform.offsetMax = new Vector2(159, -16);
        }

        private void BuildPages()
        {
            var viewport = UiKit.Rect(ScreenRect, "PageViewport");
            _pageViewport = viewport;
            UiKit.Stretch(viewport, LeftEdge, 76, 168, 10);
            viewport.gameObject.AddComponent<RectMask2D>();

            _pager = UiKit.Rect(viewport, "Pager");
            _pager.anchorMin = new Vector2(0, 0);
            _pager.anchorMax = new Vector2(2, 1);
            _pager.offsetMin = Vector2.zero;
            _pager.offsetMax = Vector2.zero;

            var invest = UiKit.Rect(_pager, "Page_Investment");
            UiKit.Anchor(invest, 0, 0, 0.5f, 1, 4, 0);
            var info = UiKit.Rect(_pager, "Page_Info");
            UiKit.Anchor(info, 0.5f, 0, 1, 1, 4, 0);

            _investmentPage = new InvestmentPage(invest, _c, _lobby);
            // 기업 선택 차례의 서버 마감으로 남은 시간을 표시한다. 진행 판정은 서버.
            _investmentPage.RemainingSeconds = () => _clock.RemainingSeconds(Store.Public, UiTime);
            _investmentPage.RemainingExact = () => _clock.RemainingExact(Store.Public, UiTime);
            _infoPage = new InfoPurchasePage(info, _c, ScreenRect);
            // 진입·청산(매매) 화면에서 확대했으면, 축소할 때 다시 매매 화면으로 돌아간다.
            _investmentPage.OpenStockPlan = id => { _zoomFromTrade = true; ShowPage(1); _infoPage.OpenCompany(id); };
            // 증강 선택 중 차트 보기: 차트 창으로 넘어가고, 차트 창 아래 버튼으로 증강 선택에 돌아온다.
            _investmentPage.ShowChart = () => ShowPage(1);
            _augmentBack = UiKit.Button(info, "◀ 증강 선택으로 돌아가기", 13, Palette.Accent, Color.white, () => ShowPage(0));
            _augmentBack.name = "AugmentBackFromChart";
            UiKit.Place((RectTransform)_augmentBack.transform, new Vector2(.5f, 0), new Vector2(.5f, 0), new Vector2(0, 6), new Vector2(230, 34));
            _augmentBack.gameObject.SetActive(false);
            _infoPage.Shrunk = () => {
                bool trading = _zoomFromTrade || Store.Public?.phase == Protocol.Investment;
                _zoomFromTrade = false; if (trading) ShowPage(0);
            };

            _pageHint = UiKit.Label(ScreenRect, "", 11, Palette.SubText, TextAnchor.LowerCenter);
            _pageHint.rectTransform.anchorMin = new Vector2(0, 0);
            _pageHint.rectTransform.anchorMax = new Vector2(1, 0);
            _pageHint.rectTransform.offsetMin = new Vector2(LeftEdge, -2);
            _pageHint.rectTransform.offsetMax = new Vector2(-168, 12);
        }

        private void BuildRightColumn()
        {
            var col = UiKit.Rect(ScreenRect, "RightColumn");
            _rightColumn = col;
            col.anchorMin = new Vector2(1, 0);
            col.anchorMax = new Vector2(1, 1);
            col.pivot = new Vector2(1, 0.5f);
            col.offsetMin = new Vector2(-160, 12);
            col.offsetMax = new Vector2(-12, -76);

            _doneButton = UiKit.Button(col, "완료", 16, Palette.Accent, Color.white, OnDoneClicked);
            UiKit.Place((RectTransform)_doneButton.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -12), new Vector2(140, 44));
            _developerTimer = UiKit.Button(col, "현재 일차부터 타이머 적용", 11, Palette.AccentSoft, Palette.Accent, () => _c.DeveloperControl("DEV_TIMER"));
            _developerPrevious = UiKit.Button(col, "이전 단계", 13, Palette.AccentSoft, Palette.Accent, () => _c.DeveloperControl("DEV_PREVIOUS"));
            _developerReset = UiKit.Button(col, "현재 단계 초기화", 13, Palette.AccentSoft, Palette.Accent, () => _c.DeveloperControl("DEV_RESET"));
            _developerTimer.name = "DeveloperTimer"; _developerPrevious.name = "DeveloperPrevious"; _developerReset.name = "DeveloperReset";
            UiKit.Place((RectTransform)_developerTimer.transform, new Vector2(.5f, 1), new Vector2(.5f, 1), new Vector2(0, -100), new Vector2(146, 38));
            UiKit.Place((RectTransform)_developerPrevious.transform, new Vector2(.5f, 1), new Vector2(.5f, 1), new Vector2(0, -146), new Vector2(140, 36));
            UiKit.Place((RectTransform)_developerReset.transform, new Vector2(.5f, 1), new Vector2(.5f, 1), new Vector2(0, -190), new Vector2(140, 36));

            // 본인 직업 카드
            // 네모 칸 대신 흰 밑줄만(방송 화면 스타일). 투명 바탕은 클릭·마우스 판정용.
            // 도트 테마: 황토 테두리 카드
            var jobFill = PixelPanel(col, "OwnJob", Palette.CardBorder, Palette.Card, out var job, raycast: true);
            _ownAugmentPanel = job.rectTransform;
            // 증강 진행도를 읽기 쉽도록 기존 직업 카드보다 넓고 높은 패널을 사용한다.
            UiKit.Place(job.rectTransform, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(12, 0), new Vector2(146, 230));
            var inner = UiKit.Rect(job.transform, "Inner");
            UiKit.Stretch(inner, 2, 2, 2, 4);
            // 제목은 위에 고정, 목록은 아래부터 쌓인다(새 증강이 생기면 기존 것 위에 하나씩 추가).
            _abilityTitle = UiKit.Label(inner, "", 14, Palette.Text, TextAnchor.UpperLeft, FontStyle.Bold);
            UiKit.Stretch(_abilityTitle.rectTransform, 10, 6, 4, 4);
            _abilityLabel = UiKit.Label(inner, "", 13, Palette.Text, TextAnchor.LowerLeft);
            UiKit.Stretch(_abilityLabel.rectTransform, 10, 26, 6, 4);
            // 주식 모드 증강 목록: 내 증강 제목 바로 아래부터 위에서 아래로 표시.
            var augmentViewport = UiKit.Rect(inner, "AugmentList");
            UiKit.Stretch(augmentViewport, 6, 30, 6, 8);
            _augmentList = UiKit.ScrollContent(augmentViewport, "AugmentRows");
            UiKit.Hover(job.gameObject, () => ShowAllPlayersPopup(job.rectTransform), HidePopup);
            UiKit.Click(job.gameObject, () => { HidePopup(); _features?.OpenAbility(); });
        }

        private void BuildTimer()
        {
            var timerInner = PixelPanel(ScreenRect, "Timer", Palette.CardBorder, Palette.Card, out var timerBox);
            _timerBox = timerBox.rectTransform;
            // 남은 시간 막대(빨강)
            var track = UiKit.Panel(timerInner, "TimerTrack", new Color32(0x1A, 0x12, 0x0C, 0xFF));
            track.rectTransform.anchorMin = new Vector2(0, 0); track.rectTransform.anchorMax = new Vector2(1, 0);
            track.rectTransform.offsetMin = new Vector2(10, 6); track.rectTransform.offsetMax = new Vector2(-10, 11);
            _timerBar = UiKit.Panel(track.transform, "TimerBar", Palette.TimerRed);
            _timerBar.rectTransform.anchorMin = Vector2.zero; _timerBar.rectTransform.anchorMax = new Vector2(1, 1);
            _timerBar.rectTransform.offsetMin = new Vector2(1, 1); _timerBar.rectTransform.offsetMax = new Vector2(-1, -1);
            // 가운데를 오른쪽 열(완료 버튼)의 가운데에 맞춘다(오른쪽 열 폭은 모드마다 달라서 갱신 때 다시 맞춤)
            UiKit.Place(_timerBox, Vector2.one, new Vector2(0.5f, 1f), new Vector2(-86, -6), new Vector2(148, 64));
            _timerText = UiKit.Label(timerInner, "", 14, Palette.Text);
            UiKit.Stretch(_timerText.rectTransform, 6, 2, 6, 12);
        }

        private void BuildBanner()
        {
            var banner = UiKit.Panel(ScreenRect, "Banner", Color.clear); // 도트 테마: 글자 크기에 맞춘 자주색 상자
            var rt = banner.rectTransform;
            rt.anchorMin = new Vector2(0, 1);
            rt.anchorMax = new Vector2(1, 1);
            rt.pivot = new Vector2(0.5f, 1);
            rt.offsetMin = new Vector2(LeftEdge, -64);
            rt.offsetMax = new Vector2(-168, -12);
            var boxFill = PixelPanel(rt, "BannerBox", Palette.MaroonBorder, Palette.Maroon, out var boxFrame);
            _bannerBox = boxFrame.rectTransform;
            _bannerText = UiKit.Label(rt, "", 16, Palette.MaroonText);
            UiKit.Stretch(_bannerText.rectTransform, 12, 4, 12, 4);
            _bannerLine = UiKit.Panel(rt, "Underline", Color.clear);
            _bannerGroup = banner.gameObject.AddComponent<CanvasGroup>();
            _bannerGroup.alpha = 0f;
            _bannerGroup.blocksRaycasts = false;
        }

        private void BuildSwapRibbon()
        {
            var ribbon = UiKit.Panel(ScreenRect, "SwapRibbon", Color.clear);
            var rt = ribbon.rectTransform;
            rt.anchorMin = new Vector2(0, 1); rt.anchorMax = new Vector2(1, 1); rt.pivot = new Vector2(0.5f, 1);
            rt.offsetMin = new Vector2(116, -66); rt.offsetMax = new Vector2(-168, -8);
            _swapText = UiKit.Label(rt, "", 20, Palette.Text, TextAnchor.MiddleCenter);
            _swapText.name = "SwapRibbonText";
            UiKit.Stretch(_swapText.rectTransform, 12, 4, 12, 8);
            _swapLine = UiKit.Panel(rt, "Underline", new Color32(0xFF, 0x6B, 0x6B, 0xFF));
            _swapGroup = ribbon.gameObject.AddComponent<CanvasGroup>();
            _swapGroup.alpha = 0f; _swapGroup.blocksRaycasts = false;
        }

        /// <summary>[실험] 교환 턴이면 누구 계좌를 조종 중인지, 내 계좌는 누가 조종 중인지 보여 준다.</summary>
        private void RefreshSwapRibbon()
        {
            var s = Store.Public;
            bool show = s?.swapTurn == true && (s.phase == Protocol.Info || s.phase == Protocol.Investment || s.phase == Protocol.Reveal);
            if (!show) { _swapText.text = ""; return; }
            string me = _c.LocalPlayerId, target = SwapRules.ActingAccount(s, me), hunter = SwapRules.ControllerOf(s, me);
            string targetName = LiveScreenModels.Name(s, target), hunterName = string.IsNullOrEmpty(hunter) ? "없음" : LiveScreenModels.Name(s, hunter);
            string text = "<color=" + SwapColor + "><b>교환 턴</b></color>  지금 <color=" + SwapColor + "><b>" + target + "</b></color>의 계좌를 운용 중 · 목표: <b>" + target + "를 최대한 떨어뜨리기</b>"
                + "\n<size=14><color=#BBBBBB>견제왕(가장 많이 떨어뜨린 1명)은 그 하락률의 " + s.swapBonusPercent + "%를 수익률로 받음 · 내 계좌는 " + hunter + "가 운용 중</color></size>";
            text = text.Replace(target, targetName);
            if (!string.IsNullOrEmpty(hunter)) text = text.Replace(hunter, hunterName);
            if (_swapText.text != text) { _swapText.text = text; FitUnderline(_swapLine, _swapText); }
        }

        // [실험] 그리기 턴: 정보 탐색·실시간 매매 중 그림 4장을 다시 여는 버튼
        private Button _drawButton;
        private void BuildDrawButton()
        {
            _drawButton = UiKit.Button(ScreenRect, "당선 그림 다시 보기", 13, Palette.Maroon, Palette.MaroonText,
                () => DrawFx.Winner(FxLayer, Store.Public?.draw, Store.View?.drawing, Store.View?.drawVote, false));
            _drawButton.name = "DrawGalleryButton";
            UiKit.Place((RectTransform)_drawButton.transform, new Vector2(.5f, 1), new Vector2(.5f, 1), new Vector2(0, -6), new Vector2(190, 26));
            _drawButton.gameObject.SetActive(false);
        }
        private void RefreshDrawButton()
        {
            var s = Store.Public;
            bool show = s?.draw?.active == true && s.draw.cards?.Length > 0 && (s.phase == Protocol.Info || s.phase == Protocol.Investment);
            if (_drawButton != null && _drawButton.gameObject.activeSelf != show) _drawButton.gameObject.SetActive(show);
        }
        private string PlayerName(string id)
        {
            var p = Store.Public?.players?.FirstOrDefault(x => x.playerId == id);
            return p == null || string.IsNullOrEmpty(p.displayName) ? id : p.displayName + "(" + id + ")";
        }

        private void BuildOverlays()
        {
            // 암전 + 팝업
            // 어둡게 덮는 층은 화면 전체(위쪽 탭·일시정지·방 나가기까지)를 덮도록 Root에 두고,
            // 정렬 순서를 따로 줘서 다른 요소보다 위에, 팝업은 그보다 한 단계 더 위에 그린다.
            _dim = UiKit.Panel(Root, "Dim", Palette.Dim);
            UiKit.Stretch(_dim.rectTransform);
            var dimCanvas = _dim.gameObject.AddComponent<Canvas>();
            dimCanvas.overrideSorting = true; dimCanvas.sortingOrder = 50;
            _dim.gameObject.SetActive(false);

            _popup = UiKit.Rect(ScreenRect, "Popup");
            var popupCanvas = _popup.gameObject.AddComponent<Canvas>();
            popupCanvas.overrideSorting = true; popupCanvas.sortingOrder = 51;
            _popup.gameObject.AddComponent<GraphicRaycaster>(); // 따로 정렬되는 캔버스도 마우스·클릭을 받게
            _popup.gameObject.SetActive(false);
        }

        private void BuildTurnIndicator()
        {
            _turnHighlight = UiKit.Rect(ScreenRect, "MyTurnHighlight"); UiKit.Stretch(_turnHighlight);
            foreach (bool horizontal in new[] { true, false })
                foreach (int side in new[] { 0, 1 })
                {
                    var edge = UiKit.Panel(_turnHighlight, "TurnEdge", Palette.Accent).rectTransform;
                    edge.anchorMin = horizontal ? new Vector2(0, side) : new Vector2(side, 0);
                    edge.anchorMax = horizontal ? new Vector2(1, side) : new Vector2(side, 1);
                    edge.pivot = horizontal ? new Vector2(.5f, side) : new Vector2(side, .5f);
                    edge.sizeDelta = horizontal ? new Vector2(0, 5) : new Vector2(5, 0);
                    edge.anchoredPosition = Vector2.zero;
                }
            _turnNoticeBackground = UiKit.Panel(ScreenRect, "PublicTurnNotice", Color.clear); // 네모 없이 글자 + 밑줄
            _turnNotice = _turnNoticeBackground.rectTransform;
            _turnNotice.anchorMin = new Vector2(0, 1); _turnNotice.anchorMax = Vector2.one;
            _turnNotice.offsetMin = new Vector2(LeftEdge, -68); _turnNotice.offsetMax = new Vector2(-168, -8);
            PixelPanel(_turnNotice, "NoticeBox", Palette.MaroonBorder, Palette.Maroon, out var noticeFrame);
            _turnNoticeBox = noticeFrame.rectTransform;
            _turnNoticeText = UiKit.Label(_turnNotice, "", 20, Palette.MaroonText, TextAnchor.MiddleCenter, FontStyle.Bold);
            _turnNoticeText.name = "PublicTurnNoticeText";
            UiKit.Stretch(_turnNoticeText.rectTransform, 12, 4, 12, 8);
            _turnNoticeLine = UiKit.Panel(_turnNotice, "Underline", Color.clear);
            _turnHighlight.gameObject.SetActive(false); _turnNotice.gameObject.SetActive(false);
        }

        private void RefreshTurnIndicator()
        {
            var state = Store.Public;
            bool active = state?.publicSelectionActive == true && !state.paused && string.IsNullOrEmpty(Store.EndReason);
            bool mine = active && state.publicSelectionPlayerId == _c.LocalPlayerId;
            _turnHighlight.gameObject.SetActive(false); _turnNotice.gameObject.SetActive(active); // 화면 테두리 강조는 쓰지 않음
            if (!active) return;
            _turnNoticeBackground.color = Color.clear;
            _turnNoticeText.color = mine ? Palette.MaroonText : Palette.Text;
            _turnNoticeText.text = mine
                ? "<size=23>지금 내 차례입니다!</size>  공용 정보 선택\n<size=13>공개할 기업을 선택하세요.</size>"
                : "<size=20>" + state.publicSelectionPlayerId + " 님의 공용 정보 선택 차례</size>\n<size=13>다음 차례까지 공개되는 정보를 확인하세요.</size>";
            if (!mine) _turnNoticeText.text = _turnNoticeText.text.Replace(state.publicSelectionPlayerId, LiveScreenModels.Name(state, state.publicSelectionPlayerId));
            FitBox(_turnNoticeBox, _turnNoticeText);
            _turnHighlight.SetAsLastSibling(); _turnNotice.SetAsLastSibling();
        }

        // ------------------------------------------------------------------
        // 갱신
        // ------------------------------------------------------------------

        public void Refresh()
        {
            var s = Store.Public;
            bool stock = s?.stockSystem == true && s.phase != Protocol.Lobby;
            bool stockDraft = stock && s.phase == Protocol.Selection;
            UiKit.Stretch(_pageViewport, LeftEdge, stock ? 70 : 76, stockDraft ? 12 : stock ? 136 : 168, 10);
            bool lobby = s?.phase == Protocol.Lobby; // 대기실: 대기실 상자와 '방 나가기' 외 버튼은 숨김
            _rightColumn.gameObject.SetActive(!stockDraft && !lobby);
            _pageHint.gameObject.SetActive(!stockDraft);
            _rightColumn.offsetMin = new Vector2(stock ? -140 : -160, 12);
            _rightColumn.offsetMax = new Vector2(stock ? -2 : -12, -76);
            ((RectTransform)_doneButton.transform).sizeDelta = new Vector2(stock ? 130 : 140, 44);
            // 타이머를 완료 버튼(오른쪽 열) 가운데에 맞춤
            if (_timerBox != null) _timerBox.anchoredPosition = new Vector2((_rightColumn.offsetMin.x + _rightColumn.offsetMax.x) * 0.5f, -8);
            // Sync before rebuilding clickable cards so a new turn uses its current deadline.
            if (s != null)
            {
                string key = s.turn + "|" + s.phase + "|" + s.selectionIndex + "|" + s.publicSelectionIndex + "|" + s.serverElapsedSeconds + "|" + s.paused;
                if (key != _clockKey)
                {
                    _clockKey = key;
                    _clock.Sync(s.serverElapsedSeconds, UiTime);
                }
            }
            DetectNotifications();
            bool paused = s?.paused == true && string.IsNullOrEmpty(Store.EndReason) && s.phase != Protocol.Ended;
            _pauseOverlay.gameObject.SetActive(paused);
            if (_pauseButton != null)
            {
                _pauseButton.gameObject.SetActive(s?.phase != Protocol.Lobby);
                bool can = s != null && s.phase != Protocol.Lobby && s.phase != Protocol.Ended && string.IsNullOrEmpty(Store.EndReason);
                UiKit.SetButton(_pauseButton, paused ? "게임 재개" : "일시정지", can, paused ? Palette.AccentSoft : Palette.Card, Palette.Text);
            }

            _turnLabel.text = s == null ? "" : "<size=19>TURN " + s.turn + (s.stockSystem ? "/" + s.totalTurns : "") + "</size>\n<size=12>" + PhaseNames.ForState(s) + "</size>";
            RefreshRanks();
            RefreshOpenPlayerPopup();
            _investmentPage.Refresh();
            _infoPage.Refresh();
            RefreshTurnIndicator();
            RefreshSwapRibbon();
            RefreshDrawButton();
            var ability = LiveScreenModels.AbilityId(Store.View?.ability?.selectedId);
            _abilityTitle.text = s?.stockSystem == true ? (s.swapTurn ? SwapRules.ActingAccount(s, _c.LocalPlayerId) + " 증강" : "내 증강") : "내 고유능력";
            _abilityLabel.text = (AbilityCatalog.Get(ability)?.Name ?? "선택 대기") + "\n<size=11>클릭하여 상태 보기</size>";
            // 새로 얻은 증강이 맨 아래에 붙고, 기존 증강은 위로 밀려 올라간다. 왼쪽 정렬 + 앞에 '-'.
            if (s?.stockSystem == true) { _abilityLabel.text = ""; RefreshAugmentList(Store.View?.portfolio); }
            else if (_augmentList != null && _augmentList.childCount > 0) { UiKit.Clear(_augmentList); _augmentKey = null; }
            UpdateTimer();
            _renderedPublic = Store.Public; _renderedView = Store.View;
        }

        /// <summary>[실험] 풀베팅: 누가 걸었는지는 숨기고 "누군가 걸었다 / 청산당했다"만 모두에게 알린다.</summary>
        private void DetectLeverage(PublicState s)
        {
            string key = s.turn + "|" + s.developerRevision;
            if (key != _leverageKey) { _leverageKey = key; _lastLeverageCount = s.leverageCount; _lastLiquidationCount = s.liquidationCount; _leverageAlertDays = 0; _mineLeverageAnnouncedTurn = 0; return; }
            if (s.phase != Protocol.Investment) return;
            var p = Store.View?.portfolio;
            string message = null;
            if (s.liquidationCount > _lastLiquidationCount)
                message = p != null && p.leverageTurn == s.turn && p.leverageLiquidated && !s.swapTurn
                    ? Palette.BadText("<b>강제 청산!</b>") + " 내 레버리지가 -30%에 닿아 " + p.leverageCompany + " 주식이 모두 팔렸습니다."
                    : Palette.BadText("<b>누군가의 레버리지가 강제 청산되었다!</b>");
            else if (s.leverageCount > _lastLeverageCount)
                message = !s.swapTurn && MineJustLevered(s, p)
                    ? "<color=#FF6B6B><b>레버리지 ×2</b></color>를 걸었습니다. 누적 -30%가 되면 강제 청산됩니다."
                    : "<color=#FF6B6B><b>누군가 레버리지를 걸었다!</b></color> 이번 턴 누군가의 수익과 손실이 2배가 됩니다.";
            _lastLeverageCount = s.leverageCount; _lastLiquidationCount = s.liquidationCount;
            if (message == null) return;
            _leverageAlert = message; _leverageAlertDays = 1;
            ShowBannerAlways(message); UiSound.Play(UiSound.Kind.Turn);
        }
        private int _mineLeverageAnnouncedTurn;
        /// <summary>방금 늘어난 레버리지가 내 것인지: 보낸 명령이 아직 처리 중이거나, 내 포트폴리오에 이번 턴 레버리지가 처음 보이면 내 것.</summary>
        private bool MineJustLevered(PublicState s, PortfolioState p)
        {
            if (_mineLeverageAnnouncedTurn == s.turn) return false;
            bool mine = Store.HasPending(LeverageRules.Use) || p != null && p.leverageTurn == s.turn && !string.IsNullOrEmpty(p.leverageCompany);
            if (mine) _mineLeverageAnnouncedTurn = s.turn;
            return mine;
        }

        private static UiBgm.Track BgmTrackFor(PublicState s)
        {
            if (s == null || s.phase == Protocol.Lobby) return UiBgm.Track.Lobby;
            if (s.phase == Protocol.Info) return UiBgm.Track.Info;
            if (s.phase == Protocol.Investment || s.phase == Protocol.Reveal) return UiBgm.Track.Market;
            return UiBgm.Track.None;
        }

        private void DetectNotifications()
        {
            var s = Store.Public;
            UiBgm.Play(BgmTrackFor(s));
            if (s != null)
            {
                string phaseKey = s.turn + "|" + s.phase + "|" + s.developerRevision;
                var day = _c.HasCurrentPlayerView ? StockRules.CurrentDay(s, Store.View?.portfolio) : null;
                bool contextChanged = phaseKey != _lastPhaseKey || day != _lastDay;
                if (contextChanged) ClearBanners();
                if (phaseKey != _lastPhaseKey)
                {
                    _lastCoins = -1;
                    _lastActiveShares = -1;
                    _lastMoneyDay = -1;
                    _lastSelector = "";
                    _lastPhaseKey = phaseKey;
                    if (s.phase == Protocol.Lobby) ShowBanner("대기실에 입장했습니다. 준비를 누르세요.");
                    else if (s.phase == Protocol.Ended && !string.IsNullOrEmpty(Store.EndReason)) ShowBanner(ErrorMessages.ToKorean(Store.EndReason));
                    else if (s.phase != Protocol.Ended && !day.HasValue && !(s.swapTurn && s.phase == Protocol.Info)) ShowBanner("<b>" + s.turn + "턴 · " + PhaseNames.ForState(s) + "</b> 단계가 시작되었습니다.");
                    if (s.phase != Protocol.Lobby && s.phase != Protocol.Ended) UiSound.Play(UiSound.Kind.Turn); // 새 단계 시작음
                    // Keep identity colors while briefly showing the exchanged operating balance.
                    if (s.swapTurn && s.phase == Protocol.Info)
                        SwapFx.Intro(FxLayer, LiveScreenModels.Name(s, SwapRules.ActingAccount(s, _c.LocalPlayerId)),
                            LiveScreenModels.Name(s, SwapRules.ControllerOf(s, _c.LocalPlayerId)), s.swapBonusPercent,
                            _c.LocalPlayerId, LiveScreenModels.Name(s, _c.LocalPlayerId),
                            s.liveAssets?.FirstOrDefault(a => a.playerId == _c.LocalPlayerId)?.totalAssets ?? 0,
                            s.liveAssets?.FirstOrDefault(a => a.playerId == SwapRules.ActingAccount(s, _c.LocalPlayerId))?.totalAssets ?? 0);
                    // 화면 전환 효과: 도트 글리치 띠(대기실·종료·정산 결과 제외, 교환 턴 안내 카드가 뜨는 때도 제외)
                    else if (s.phase != Protocol.Lobby && s.phase != Protocol.Ended && s.phase != Protocol.Result)
                        PhaseTransitionFx.Play(FullFxLayer, (s.stockSystem ? s.turn + "/" + s.totalTurns : s.turn.ToString()) + "턴", PhaseNames.ForState(s));
                    if (s.phase == Protocol.Info || s.phase == Protocol.Reveal) ShowPage(1);
                    if (s.phase == Protocol.Lobby || s.phase == Protocol.Selection || s.phase == StockRules.AugmentPhase || s.phase == DrawRules.Phase || s.phase == DrawRules.VotePhase || s.phase == Protocol.Investment || s.phase == Protocol.Result) ShowPage(0);
                    // [실험] 그리기 턴: 정보 탐색 시작에 투표 결과 발표(동점이면 룰렛), 시장 공개 때 정답 발표(내 그림·공개 주가가 도착한 뒤에 띄움)
                    if (s.draw?.active == true && s.phase == Protocol.Info)
                        DelayedAction.Run(FxLayer, 0.7f, () => DrawFx.Winner(FxLayer, Store.Public?.draw, Store.View?.drawing, Store.View?.drawVote, true));
                    if (s.draw?.revealed == true && s.phase == Protocol.Reveal)
                        DelayedAction.Run(FxLayer, 0.8f, () => DrawFx.Reveal(FxLayer, Store.Public?.draw, Store.Revealed, _c.LocalPlayerId, PlayerName));
                }
                if (s.phase == Protocol.Selection && s.currentPlayerId != _lastSelector)
                {
                    ClearBanners();
                    _lastSelector = s.currentPlayerId;
                    if (s.currentPlayerId == _c.LocalPlayerId) UiSound.Play(UiSound.Kind.Turn); // 내 차례 알림음
                    if (s.currentPlayerId == _c.LocalPlayerId) ShowBanner(Palette.GoodText("<b>내 차례입니다.</b>") + " " + (s.stockSystem ? "주식 보유량을 정하세요." : "기업을 선택하세요."));
                }
                string publicSelector = s.publicSelectionActive ? s.turn + "|" + s.publicSelectionIndex + "|" + s.publicSelectionPlayerId : "";
                if (publicSelector != _lastPublicSelector)
                {
                    ClearBanners();
                    _lastPublicSelector = publicSelector;
                    if (s.publicSelectionActive)
                    {
                        if (s.publicSelectionPlayerId == _c.LocalPlayerId) ShowPage(1);
                    }
                }
                if (contextChanged && day.HasValue && !s.swapTurn && _leverageAlertDays > 0 && s.phase == Protocol.Investment)
                { _leverageAlertDays--; ShowBannerAlways(_leverageAlert); } // 레버리지 알림이 다음 일차 알림에 바로 지워지지 않게 한 번 더 보여 준다
                else if (contextChanged && day.HasValue && !s.swapTurn) // 교환 턴에는 일차 알림 대신 교환 턴 안내 띠를 계속 보여 준다
                    ShowBanner("<b>" + s.turn + "턴 · 현재 " + day.Value + "일차</b> 주가 공개");
                DetectLeverage(s);
                _lastDay = day;
            }

            var v = Store.View;
            if (v != null)
            {
                // 코인으로 정보를 살 때마다 뜨던 알림은 너무 자주 나와서 띄우지 않는다(남은 코인은 정보 구매 창 위쪽에 항상 표시됨)
                // 효과음: 같은 단계 안에서 코인이 줄면(정보 구매) 짤랑, 보유 주식이 늘면 매수음·줄면 매도음
                if (_lastCoins >= 0 && v.coins < _lastCoins) UiSound.Play(UiSound.Kind.Coin);
                _lastCoins = v.coins;
                int activeShares = v.portfolio?.holdings?.Sum(h => h.activeShares) ?? 0;
                if (_lastActiveShares >= 0 && activeShares != _lastActiveShares)
                    UiSound.Play(activeShares > _lastActiveShares ? UiSound.Kind.Buy : UiSound.Kind.Sell);
                _lastActiveShares = activeShares;
                DetectMoneyChange(s, v);
            }

            if (Store.EndReason != _lastEndReason)
            {
                _lastEndReason = Store.EndReason;
                if (!string.IsNullOrEmpty(_lastEndReason)) { ClearBanners(); ShowBanner(Palette.BadText(ErrorMessages.ToKorean(_lastEndReason))); }
            }

            if (Store.OrderLocked && !_lastLocked && (s?.phase == Protocol.Investment || s?.phase == Protocol.Reveal)) ShowBanner(Palette.GoodText("주문이 확정되었습니다."));
            _lastLocked = Store.OrderLocked;

            var board = Store.Scoreboard;
            if (board != null && board.turn != _lastBoardTurn && board.rows != null && board.rows.Length > 0
                && board.turn == s?.turn && (s.phase == Protocol.Result || s.phase == Protocol.Ended))
            {
                _lastBoardTurn = board.turn;
                var top = board.rows.OrderBy(r => r.rank).First();
                var mine = board.rows.FirstOrDefault(r => r.playerId == _c.LocalPlayerId);
                // 차트(시장 공개)를 다 본 뒤 최종 결과가 나오는 순간: 매 턴 크게 '결과 발표' → 이어서 내 정산 카드·역전 표시
                var fx = FxLayer;
                // [실험] 교환 턴: 먼저 '견제왕 발표'를 보여 주고, 끝난 뒤 평소 결과 연출을 이어서 보여 준다.
                bool swapBoard = board.rows.Any(r => r != null && !string.IsNullOrEmpty(r.swapAccountId));
                float lead = swapBoard ? SwapCeremonySeconds(board) : 0f;
                if (swapBoard) SwapFx.Ceremony(fx, board.rows, _c.LocalPlayerId, id => LiveScreenModels.Name(Store.Public, id));
                int announceTurn = board.turn; bool announceFinal = board.gameComplete;
                DelayedAction.Run(fx, lead, () => ResultAnnouncement.Play(FullFxLayer, announceTurn, announceFinal));
                float afterAnnouncement = lead + 1.8f;
                if (mine != null)
                {
                    long before = _fxAssets.TryGetValue(mine.playerId, out var b) ? b : mine.totalAssets - mine.cumulativeProfit;
                    int turnNo = board.turn, rank = mine.rank, ret = mine.turnReturnBps; long now = mine.totalAssets; bool complete = board.gameComplete;
                    DelayedAction.Run(fx, afterAnnouncement, () => SettlementFx.Play(FullFxLayer, turnNo, complete, rank, ret, before, now));
                }
                // 역전: 직전 순위와 비교해 누가 누구를 제쳤는지
                var reversal = ReversalFx.Describe(_fxRanks, board.rows.Where(r => r != null).Select(r => new KeyValuePair<string, int>(r.playerId, r.rank)),
                    id => LiveScreenModels.Name(s, id), out bool reversalMine, _c.LocalPlayerId);
                if (reversal != null) ReversalFx.Play(fx, reversal, reversalMine, afterAnnouncement + 0.8f);
                foreach (var row in board.rows) if (row != null) { _fxAssets[row.playerId] = row.totalAssets; _fxRanks[row.playerId] = row.rank; }
                ShowBanner(board.gameComplete ? (s.totalTurns > 0 ? s.totalTurns : 10) + "턴 최종 승자 · " + LiveScreenModels.Name(s, board.winnerPlayerId) :
                    board.turn + "턴 정산 완료 · 1위 " + LiveScreenModels.Name(s, top.playerId) + " (" + DisplayFormat.Percent(top.turnReturnBps) + ")");
            }
        }

        private string _lastEndReason = "";

        private void OnAutomatic(string resultType)
        {
            if (resultType == CommandTypes.ResultOf(CommandTypes.SelectCompany) && Store.Public?.phase == Protocol.Selection)
                ShowBanner("<color=#E0D2B4>시간이 초과되어 기업이 자동 선택되었습니다.</color>");
            else if (resultType == CommandTypes.ResultOf(CommandTypes.SubmitInvestment) && (Store.Public?.phase == Protocol.Investment || Store.Public?.phase == Protocol.Reveal))
                ShowBanner("<color=#E0D2B4>투자 시간이 끝나 주문이 자동 확정되었습니다. 적용된 구간과 비중은 확정 주문에서 확인하세요.</color>");
        }

        private void OnError(ClientError error)
        {
            ShowBannerAlways(Palette.BadText(ErrorMessages.ToKorean(error.ErrorCode)));
        }

        // 순위 칸 애니메이션용: 직전에 보여 준 순서와 총자산
        private List<string> _shownOrder = new List<string>();
        private readonly Dictionary<string, long> _shownAssets = new Dictionary<string, long>();
        private int _rankBaselineTurn = -1;

        /// <summary>정산 결과로 순서가 바뀌면 각 칸이 이전 자리에서 새 자리로 미끄러지듯 이동하고,
        /// 총자산은 이전 값에서 새 값으로 세어 올라간다(표시 효과만, 값은 서버 결과 그대로).</summary>
        private void RefreshRanks()
        {
            var rows = RankRows();
            var order = rows.Select(r => r.PlayerId).ToList();
            bool reordered = _shownOrder.Count > 0 && !order.SequenceEqual(_shownOrder);
            int currentTurn = Store.Public?.turn ?? 0;
            bool suppressRankDelta = currentTurn != _rankBaselineTurn || currentTurn <= 0 || Store.Public?.phase == Protocol.Lobby;
            for (int i = 0; i < _slots.Count; i++)
            {
                var row = i < rows.Count ? rows[i] : null;
                int from = !suppressRankDelta && reordered && row != null ? _shownOrder.IndexOf(row.PlayerId) : -1;
                long? prevAssets = null;
                if (row != null && row.HasAssets && _shownAssets.TryGetValue(row.PlayerId, out var before)) prevAssets = before;
                _slots[i].Set(row, _c.LocalPlayerId, from, prevAssets, i * 0.08f);
            }
            _shownOrder = order;
            _rankBaselineTurn = currentTurn;
            foreach (var r in rows)
                if (r.HasAssets) _shownAssets[r.PlayerId] = r.DisplayAssets;
        }

        /// <summary>정산 결과가 있으면 순위대로, 없으면 참가자 순서대로.</summary>
        internal List<RankRow> RankRows()
        {
            var board = Store.Scoreboard;
            bool liveStock = Store.Public?.stockSystem == true && Store.Public.turn > 0 && Store.Public.phase != Protocol.Lobby;
            bool currentBoard = board?.rows != null && board.rows.Length > 0 && Store.Public != null
                && board.turn == Store.Public.turn && (Store.Public.phase == Protocol.Result || Store.Public.phase == Protocol.Ended);
            if (!liveStock && currentBoard)
                return board.rows.OrderBy(r => r.rank).ThenBy(r => r.playerId)
                    .Select(r => new RankRow { PlayerId = r.playerId, Name = LiveScreenModels.Name(Store.Public, r.playerId), Rank = r.rank, Score = r,
                        AugmentProgress = Store.Public.players?.FirstOrDefault(p => p.playerId == r.playerId)?.augmentProgress,
                        RealizedAugmentBonus = Store.Public.players?.FirstOrDefault(p => p.playerId == r.playerId)?.realizedAugmentBonus ?? 0 }).ToList();

            var players = Store.Public?.players;
            if (players == null) return new List<RankRow>();
            var initial = (Store.Public.initialPlayerOrder ?? players.Select(p => p.playerId).ToArray())
                .Select((id, index) => new { id, index }).ToDictionary(x => x.id, x => x.index);
            if (liveStock && Store.Public.swapTurn)
            {
                var accounts = (Store.Public.liveAssets ?? Array.Empty<LiveAssetRow>()).ToDictionary(a => a.playerId);
                return players.Select(p => {
                    string account = SwapRules.ActingAccount(Store.Public, p.playerId);
                    accounts.TryGetValue(account, out var balance);
                    var outcome = currentBoard ? board.rows.FirstOrDefault(r => r.playerId == p.playerId) : null;
                    var owner = players.FirstOrDefault(a => a.playerId == account);
                    return new RankRow { PlayerId = p.playerId, Name = LiveScreenModels.Name(Store.Public, p.playerId), Connected = p.connected,
                        AccountId = account, SwapReturnBps = outcome?.swapAccountReturnBps ?? balance?.turnReturnBps ?? 0,
                        LiveAssets = balance?.totalAssets, AugmentProgress = owner?.augmentProgress, RealizedAugmentBonus = owner?.realizedAugmentBonus ?? 0 };
                }).OrderBy(r => r.SwapReturnBps).ThenBy(r => initial.TryGetValue(r.PlayerId, out var i) ? i : int.MaxValue)
                    .Select((r, index) => { r.Rank = index + 1; return r; }).ToList();
            }
            var live = (Store.Public.liveAssets ?? new LiveAssetRow[0]).ToDictionary(x => x.playerId, x => x.totalAssets);
            bool hasChanged = liveStock && live.Values.Any(v => v != StockRules.InitialAssets);
            var rows = players.Select(p => new RankRow {
                PlayerId = p.playerId, Name = LiveScreenModels.Name(Store.Public, p.playerId), Rank = 0, Connected = p.connected,
                LiveAssets = live.TryGetValue(p.playerId, out var value) ? value : (long?)null, AugmentProgress = p.augmentProgress,
                RealizedAugmentBonus = p.realizedAugmentBonus
            });
            return (hasChanged ? rows.OrderByDescending(r => r.DisplayAssets) : rows.OrderBy(r => initial.TryGetValue(r.PlayerId, out var i) ? i : int.MaxValue))
                .Select((r, index) => { r.Rank = hasChanged ? index + 1 : 0; return r; }).ToList();
        }

        // ------------------------------------------------------------------
        // 매 프레임: 타이머·전광판·슬라이드
        // ------------------------------------------------------------------

        private void Update()
        {
            if (_c == null) return;
            // A missed change callback must not leave the new turn using an old timer/UI.
            if (!ReferenceEquals(_renderedPublic, Store.Public) || !ReferenceEquals(_renderedView, Store.View)) Refresh();
            if (Store.Public?.turn > 0 && !_c.HasCurrentPlayerView && string.IsNullOrEmpty(Store.EndReason))
            {
                if (_missingViewSince < 0) _missingViewSince = Time.realtimeSinceStartup;
                if (Time.realtimeSinceStartup - _missingViewSince >= .5f && _viewRefreshTurn != Store.Public.turn)
                { _viewRefreshTurn = Store.Public.turn; _c.RefreshPlayerView(); }
            }
            else _missingViewSince = -1;
            UpdateTimer();
            UpdateUrgency();
            ClearDraftsOnOutsideClick();
            if (Store.Public?.phase == Protocol.Selection) _investmentPage.Tick();
            UpdateBanner();
            if (_swapGroup != null) // 교환 턴 안내 띠: 전광판 알림·공용 정보 차례 안내가 없을 때만 보인다
                _swapGroup.alpha = string.IsNullOrEmpty(_swapText.text) || _turnNotice.gameObject.activeSelf ? 0f : 1f - _bannerGroup.alpha;

            bool augmentPeek = Store.Public?.stockSystem == true && Store.Public.phase == StockRules.AugmentPhase;
            if (_augmentBack != null && _augmentBack.gameObject.activeSelf != augmentPeek)
            {
                _augmentBack.gameObject.SetActive(augmentPeek);
                if (augmentPeek) _augmentBack.transform.SetAsLastSibling(); // 차트 위에 보이게
            }
            _pageT = Mathf.MoveTowards(_pageT, _pageTarget, Time.unscaledDeltaTime * 4f);
            float e = Mathf.SmoothStep(0, 1, _pageT);
            _pager.anchorMin = new Vector2(-e, 0);
            _pager.anchorMax = new Vector2(2 - e, 1);
            _pageHint.text = ""; // 화면 아래 안내 문구는 표시하지 않음(가장자리 클릭 이동은 그대로 동작)


        }

        private readonly List<RaycastResult> _clickHits = new List<RaycastResult>();

        /// <summary>차트·버튼이 아닌 곳을 누르면 확정(예약·구매)하지 않은 구간 선택 표시를 지운다.</summary>
        private void ClearDraftsOnOutsideClick()
        {
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (_infoPage == null || mouse == null || !mouse.leftButton.wasPressedThisFrame || EventSystem.current == null) return;
            var data = new PointerEventData(EventSystem.current) { position = mouse.position.ReadValue() };
            _clickHits.Clear();
            EventSystem.current.RaycastAll(data, _clickHits);
            if (_clickHits.Count > 0 && _clickHits[0].gameObject != null)
            {
                var hit = _clickHits[0].gameObject;
                if (hit.GetComponentInParent<Selectable>() != null || hit.GetComponentInParent<ChartPointerLayer>() != null
                    || hit.GetComponentInParent<BarChartGraphic>() != null) return; // 차트·버튼·입력칸을 누른 것
            }
            _infoPage.ClearUnconfirmed();
        }

        /// <summary>단계 마감 10초 전부터 가장자리를 붉게(남을수록 진하게). 시장 공개·정산·대기실·종료·일시정지는 제외.</summary>
        private void UpdateUrgency()
        {
            if (_urgency == null) return;
            var s = Store.Public;
            float level = 0f;
            if (s != null && !s.paused && s.phaseEndsAtServerSeconds > 0
                && s.phase != Protocol.Lobby && s.phase != Protocol.Ended && s.phase != Protocol.Reveal && s.phase != Protocol.Result)
            {
                double remain = s.phaseEndsAtServerSeconds - _clock.EstimatedServerSeconds(UiTime);
                if (remain > 0 && remain <= 10) level = 0.45f + 0.55f * (float)(1 - remain / 10);
            }
            _urgency.SetLevel(level);
            _urgency.Update();
        }

        private void UpdateTimer()
        {
            var s = Store.Public;
            bool developer = s?.developerMode == true && s.stockSystem && _c.IsHost && s.turn > 0 && s.phase != Protocol.Ended;
            _developerTimer.gameObject.SetActive(developer && s.phase == Protocol.Investment);
            _developerPrevious.gameObject.SetActive(developer); _developerReset.gameObject.SetActive(developer);
            UiKit.SetButton(_developerTimer, s?.developerTimerRunning == true ? "타이머 중지 · 수동 전환" : "현재 일차부터 타이머 적용",
                developer && !s.paused, Palette.AccentSoft, Palette.Accent);
            _developerPrevious.interactable = developer && !s.paused && s.developerCanGoBack;
            _developerReset.interactable = developer && !s.paused;
            // The action area stays at the top. The augment panel is confined below it.
            UiKit.Place((RectTransform)_doneButton.transform, new Vector2(.5f, 1), new Vector2(.5f, 1),
                new Vector2(0, developer ? -48 : -8), new Vector2(s?.stockSystem == true ? 130 : 140, 44));
            float reserved = developer ? 244 : 74;
            float augmentHeight = Mathf.Max(0, Mathf.Min(230, _rightColumn.rect.height - reserved));
            _ownAugmentPanel.anchorMin = Vector2.zero; _ownAugmentPanel.anchorMax = new Vector2(1, 0);
            _ownAugmentPanel.pivot = new Vector2(.5f, 0);
            _ownAugmentPanel.offsetMin = Vector2.zero; _ownAugmentPanel.offsetMax = new Vector2(0, augmentHeight);
            _ownAugmentPanel.gameObject.SetActive(augmentHeight >= 42);
            if (s == null)
            {
                _timerText.text = "접속 대기";
                UiKit.SetButton(_doneButton, "상태 갱신 중", false, Palette.Disabled, Palette.DisabledText);
                return;
            }

            if (!PhaseClock.HasDeadline(s) && !s.developerMode)
            {
                _timerText.text = ""; // '시간 제한 없음' 문구는 표시하지 않음
                _timerText.color = Palette.Text;
                UiKit.SetButton(_doneButton, "완료", false, Palette.Disabled, Palette.DisabledText);
                return;
            }

            if (s.paused)
            {
                _timerText.text = "<size=11>일시정지</size>\n<size=28><b>" + DisplayFormat.Clock(_clock.RemainingSeconds(s, UiTime)) + "</b></size>";
                _timerText.color = Palette.Text;
                UiKit.SetButton(_doneButton, "일시정지 중", false, Palette.Disabled, Palette.DisabledText);
                return;
            }

            int remain = _clock.RemainingSeconds(s, UiTime);
            string what = s.publicSelectionActive ? "공용 공개 " + (s.publicSelectionIndex + 1) + "/4 · " + s.publicSelectionPlayerId
                : s.phase == Protocol.Selection
                ? (string.IsNullOrEmpty(s.currentPlayerId) ? "선택" : s.currentPlayerId + " 차례")
                : PhaseNames.Korean(s.phase);
            _timerText.text = "<size=11>" + (remain == 0 ? "서버 진행 대기" : what) + "</size>\n<size=26><color=#" + ColorUtility.ToHtmlStringRGB(Palette.TimerRed) + ">" + DisplayFormat.Clock(remain) + "</color></size>";
            UpdateTimerBar(s);
            // 시간 숫자에 남아 있는 고정 빨간색 Rich Text 태그를 제거해 시간대별 색상이 적용되게 한다.
            _timerText.text = _timerText.text.Replace("<color=#" + ColorUtility.ToHtmlStringRGB(Palette.TimerRed) + ">", "").Replace("</color>", "");
            if (s.developerMode && !PhaseClock.HasDeadline(s)) _timerText.text = "<size=11>개발자 모드 · " + what + "</size>\n<size=22><b>수동 진행</b></size>";
            int timerBand = remain <= 3 ? 3 : remain <= 5 ? 2 : remain <= 15 ? 1 : 0;
            Color timerWarning = new Color32(0xFF, 0xD1, 0x54, 0xFF);
            Color timerColor = timerBand >= 2 ? Palette.Bad : timerBand == 1 ? timerWarning : Palette.Text;
            if (timerBand == 3)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 11f);
                _timerText.transform.localScale = Vector3.one * Mathf.Lerp(1f, 1.12f, pulse);
                timerColor.a = Mathf.Lerp(0.45f, 1f, pulse);
            }
            else
            {
                _timerText.transform.localScale = Vector3.one;
            }
            _timerText.color = timerColor;
            bool tensionPhase = (s.phase == Protocol.Selection || s.phase == Protocol.Investment)
                && !s.publicSelectionActive;
            if (tensionPhase && remain > 0 && remain <= 5 && remain != _lastTimerSecond)
                UiSound.Play(UiSound.Kind.Warning);
            _lastTimerSecond = remain;

            bool can = _c.CanCompleteStep();
            bool done = _c.IsDoneForCurrentPhase;
            string label = done ? "완료함 · 대기 중"
                : s.phase == Protocol.Investment ? (Store.OrderLocked ? "다른 참가자 대기" : s.stockSystem ? "실시간 매매 중" : "주문 확정 시 진행")
                : s.phase == Protocol.Selection ? (s.stockSystem ? "매수 완료 시 진행" : "선택 시 자동 진행")
                : s.phase == DrawRules.Phase ? "모두 제출 시 진행"
                : s.phase == DrawRules.VotePhase ? "모두 투표 시 진행"
                : "완료";
            if (!can && s.phase == DrawRules.Phase && !done) label = "그림 제출 시 진행";
            if (!can && s.phase == DrawRules.VotePhase && !done) label = "투표 시 진행";
            if (s.developerMode && can) label = s.stockSystem && s.phase == Protocol.Investment ? "확인 · 다음 일차" : "확인 · 다음 단계";
            _doneButton.name = developer ? "DeveloperNext" : s.stockSystem && s.phase == Protocol.Investment ? "LiveTradingStatus" : "PhaseComplete";
            UiKit.SetButton(_doneButton, label, can, can ? Palette.Accent : Palette.Disabled, can ? Color.white : Palette.DisabledText);
        }

        /// <summary>남은 시간 막대: 이번 단계에서 본 가장 긴 남은 시간을 100%로 본다.</summary>
        private void UpdateTimerBar(PublicState s)
        {
            if (_timerBar == null || s == null) return;
            string key = s.turn + "|" + s.phase + "|" + s.selectionIndex + "|" + s.publicSelectionIndex + "|" + s.developerRevision;
            float left = (float)_clock.RemainingExact(s, UiTime);
            if (key != _timerKey) { _timerKey = key; _timerMax = 0f; }
            _timerMax = Mathf.Max(_timerMax, left);
            float f = _timerMax > 0f ? Mathf.Clamp01(left / _timerMax) : 0f;
            _timerBar.rectTransform.anchorMax = new Vector2(f, 1);
        }

        private void RefreshAugmentList(PortfolioState portfolio)
        {
            string[] augments = portfolio?.augments ?? new string[0];
            string key = string.Join(",", augments) + "|" + (portfolio?.processedDay ?? 0) + "|" + (portfolio?.downturnEntries ?? 0)
                + "|" + (portfolio?.leverageTurn ?? 0) + ":" + portfolio?.leverageCompany + ":" + (portfolio?.leverageLiquidated ?? false)
                + "|" + string.Join(";", (portfolio?.holdings ?? new PortfolioHolding[0]).Select(h =>
                h.companyId + ":" + h.shares + ":" + h.buyDays + ":" + h.heldDays + ":" + h.steadyBuyReady + ":" + h.holdToEndReady + ":" + h.estimatedAugmentBonus));
            if (key == _augmentKey) return;
            _augmentKey = key; UiKit.Clear(_augmentList);
            const float rowHeight = 144f;
            _augmentList.sizeDelta = new Vector2(0, augments.Length * rowHeight);
            for (int i = 0; i < augments.Length; i++)
            {
                var row = UiKit.Rect(_augmentList, "Augment_" + augments[i]);
                row.anchorMin = new Vector2(0, 1); row.anchorMax = new Vector2(1, 1); row.pivot = new Vector2(0, 1);
                row.offsetMin = new Vector2(0, -(i + 1) * rowHeight); row.offsetMax = new Vector2(0, -i * rowHeight);
                BuildAugmentProgressRow(row, augments[i], portfolio);
            }
        }

        private void BuildAugmentProgressRow(RectTransform row, string id, PortfolioState portfolio)
        {
            var holdings = portfolio?.holdings ?? new PortfolioHolding[0];
            var active = holdings.Where(h => h.shares > 0).ToArray();
            var augmentName = UiKit.Label(row, StockRules.Category(id) + "\n" + StockRules.Name(id), 10, Palette.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            UiKit.Place(augmentName.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, -2), new Vector2(130, 32));

            if (id == "STEADY_BUY" || id == "HOLD_TO_END" || id == "LONG_TERM")
            {
                var targets = active.OrderByDescending(v => v.shares).ThenBy(v => v.companyId).Take(2).ToArray();
                if (targets.Length == 0)
                {
                    BuildSingleGaugeRow(row, "CompanyProgress_Empty", 0f, false, "<b>진행 대기</b>\n<size=9>매수 후 조건 진행</size>", 0);
                    return;
                }
                for (int i = 0; i < targets.Length; i++)
                {
                    var h = targets[i];
                    float progress = id == "STEADY_BUY"
                        ? (Mathf.Clamp01(h.buyDays / 2f) + Mathf.Clamp01(h.heldDays / 12f)) * .5f
                        : id == "LONG_TERM"
                            ? Mathf.Clamp01(h.heldDays / 10f)
                            : Mathf.Clamp01(h.heldDays / 25f);
                    bool ready = id == "STEADY_BUY" ? h.steadyBuyReady : id == "LONG_TERM" ? h.heldDays >= 10 : h.holdToEndReady;
                    string detail = id == "STEADY_BUY"
                        ? "매수 " + Math.Min(2, h.buyDays) + "/2\n보유 " + Math.Min(12, h.heldDays) + "/12" + (ready ? " · 3배 ✓" : "")
                        : id == "LONG_TERM"
                            ? "보유 " + Math.Min(10, h.heldDays) + "/10일" + (ready ? "\n양수 3배 ✓" : "\n10일 시 3배")
                            : "보유 " + Math.Min(25, h.heldDays) + "/25" + (ready ? "\n5배 조건 ✓" : "\n1턴 끝까지 보유");
                    BuildSingleGaugeRow(row, "CompanyProgress_" + h.companyId, progress, ready, "<b>" + h.companyId + "</b>\n<size=8>" + detail + "</size>", i);
                }
                return;
            }

            if (id == "DIVERSIFY")
            {
                int count = holdings.Count(h => h.shares >= 3);
                bool ready = count >= 3;
                BuildSingleGaugeRow(row, "ConditionProgress", Mathf.Clamp01(count / 3f), ready,
                    "<b>3주+ 기업 " + Math.Min(3, count) + "/3</b>\n<size=8>" + (ready ? "손실 20% 완화 ✓" : "3개 이상 보유 시") + "</size>", 0);
                return;
            }

            if (id == "BIO_RESEARCH" || id == "SPACE_PIONEER")
            {
                string targetCo = id == "BIO_RESEARCH" ? "BIO" : "SPACE";
                int shares = holdings.FirstOrDefault(h => h.companyId == targetCo)?.shares ?? 0;
                bool expanded = shares > StockRules.PersonalLimit;
                BuildSingleGaugeRow(row, "ConditionProgress", Mathf.Clamp01(shares / 15f), expanded,
                    "<b>" + targetCo + " " + shares + "/15주</b>\n<size=8>" + (expanded ? "한도 확장 적용 ✓" : "최대 15주 보유 가능") + "</size>", 0);
                return;
            }

            if (id == "CONCENTRATION")
            {
                int maxShares = holdings.Where(h => h.companyId != "BANK").Select(h => h.shares).DefaultIfEmpty(0).Max();
                bool expanded = maxShares > StockRules.PersonalLimit;
                BuildSingleGaugeRow(row, "ConditionProgress", Mathf.Clamp01(maxShares / 12f), expanded,
                    "<b>최대 " + maxShares + "/12주</b>\n<size=8>" + (expanded ? "한도 확장 적용 ✓" : "전체 12주 한도") + "</size>", 0);
                return;
            }

            if (id == "HIDDEN_LOSS_CONTROL")
            {
                int day = portfolio?.processedDay ?? 0;
                bool hasNonBank = holdings.Any(h => h.companyId != "BANK" && (h.shares > 0 || h.estimatedAugmentBonus != 0));
                bool activeNow = day >= 26 && hasNonBank;
                float prog = day >= 26 ? 1f : Mathf.Clamp01(day / 26f);
                string text = day >= 26
                    ? (hasNonBank ? "<b>HIDDEN 구간</b>\n<size=8>손실20·수익50 ✓</size>" : "<b>HIDDEN 구간</b>\n<size=8>비은행 미보유</size>")
                    : "<b>26일차 대기</b>\n<size=8>진행 " + day + "/26일</size>";
                BuildSingleGaugeRow(row, "ConditionProgress", prog, activeNow, text, 0);
                return;
            }

            if (id == "DOWNTURN_EXPLORER")
            {
                int entries = Math.Min(3, portfolio?.downturnEntries ?? 0);
                bool completed = entries >= 3;
                BuildSingleGaugeRow(row, "ConditionProgress", entries / 3f, completed,
                    "<b>하락 진입 " + entries + "/3</b>\n<size=8>" + (completed ? "3회 수익 전환 완료 ✓" : "3회 도달 시 수익 전환") + "</size>", 0);
                return;
            }

            if (id == LeverageRules.Id)
            {
                bool used = (portfolio?.leverageTurn ?? 0) > 0;
                bool liquidated = portfolio?.leverageLiquidated == true;
                string text = !used
                    ? "<b>사용 대기</b>\n<size=8>게임당 1회 2배</size>"
                    : liquidated
                        ? "<b>" + portfolio.leverageCompany + "</b>\n<size=8>누적 -30% 강제 청산</size>"
                        : "<b>" + portfolio.leverageCompany + "</b>\n<size=8>레버리지 2배 ✓</size>";
                BuildSingleGaugeRow(row, "ConditionProgress", used ? 1f : 0f, used && !liquidated, text, 0);
                return;
            }

            BuildSingleGaugeRow(row, "ConditionProgress", 1f, true, "<b>효과 적용 중</b>\n<size=8>조건 활성 ✓</size>", 0);
        }

        private static void BuildSingleGaugeRow(RectTransform row, string name, float progress, bool ready, string labelText, int index)
        {
            var item = UiKit.Rect(row, name);
            item.anchorMin = new Vector2(0, 1); item.anchorMax = new Vector2(1, 1); item.pivot = new Vector2(0, 1);
            const float gaugeSize = 38f;
            const float firstGaugeCenter = 61f;
            float itemTop = firstGaugeCenter - gaugeSize * .5f + index * 58f;
            item.offsetMin = new Vector2(0, -itemTop - gaugeSize); item.offsetMax = new Vector2(0, -itemTop);

            var back = UiKit.Panel(item, "GaugeBack", new Color(0.08f, 0.07f, 0.06f, .95f));
            UiKit.Place(back.rectTransform, new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(18, 0), new Vector2(gaugeSize, gaugeSize));
            back.sprite = ProgressRing; back.type = Image.Type.Simple; back.preserveAspect = true;

            var fill = UiKit.Panel(item, "GaugeFill", ready ? new Color32(0x32, 0x91, 0xFF, 0xFF) : (progress > 0f ? new Color32(0xD6, 0xA9, 0x42, 0xFF) : new Color32(0x8A, 0x70, 0x43, 0xFF)));
            UiKit.Place(fill.rectTransform, new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(18, 0), new Vector2(gaugeSize, gaugeSize));
            fill.sprite = ProgressRing; fill.type = Image.Type.Filled; fill.fillMethod = Image.FillMethod.Radial360;
            fill.fillOrigin = 2; fill.fillClockwise = true; fill.fillAmount = ready ? 1f : Mathf.Clamp01(progress); fill.preserveAspect = true;

            var percent = UiKit.Label(item, ready ? "✓" : Mathf.RoundToInt(Mathf.Clamp01(progress) * 100f) + "%", ready ? 16 : 8,
                ready ? new Color32(0xB8, 0xE7, 0xFF, 0xFF) : (progress > 0f ? Palette.Text : Palette.SubText), TextAnchor.MiddleCenter, FontStyle.Bold);
            UiKit.Place(percent.rectTransform, new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(18, 0), new Vector2(gaugeSize, gaugeSize));

            var text = UiKit.Label(item, labelText, 9, Palette.Text, TextAnchor.MiddleLeft);
            UiKit.Stretch(text.rectTransform, 62, 2, 2, 2);
        }

        private static string AugmentProgressLine(string id, PortfolioHolding[] holdings)
        {
            var all = holdings ?? new PortfolioHolding[0];
            var active = all.Where(h => h.shares > 0).ToArray();
            if (id == "STEADY_BUY")
            {
                var rows = active.OrderByDescending(v => v.shares).ThenBy(v => v.companyId).Take(2).ToArray();
                if (rows.Length == 0) return "아직 매수 전";
                return string.Join("\n", rows.Select(h => h.companyId + "\n매수일 " + Math.Min(2, h.buyDays) + "/2 · 보유일 " + Math.Min(12, h.heldDays) + "/12" + (h.steadyBuyReady ? " ✓" : "")));
            }
            if (id == "HOLD_TO_END")
            {
                var rows = active.OrderByDescending(v => v.shares).ThenBy(v => v.companyId).Take(2).ToArray();
                if (rows.Length == 0) return "아직 보유 전";
                return string.Join("\n", rows.Select(h => h.companyId + "\n보유일 " + Math.Min(25, h.heldDays) + "/25" + (h.holdToEndReady ? " ✓" : " · 1턴 끝까지 보유 필요")));
            }
            if (id == "LONG_TERM")
            {
                var rows = active.OrderByDescending(v => v.heldDays).ThenBy(v => v.companyId).Take(2).ToArray();
                if (rows.Length == 0) return "아직 보유 전";
                return string.Join("\n", rows.Select(h => h.companyId + "\n보유일 " + Math.Min(10, h.heldDays) + "/10" + (h.heldDays >= 10 ? " ✓" : "")));
            }
            if (id == "DIVERSIFY")
            {
                int count = all.Count(h => h.shares >= 3);
                return "3주+ 기업 " + Math.Min(3, count) + "/3" + (count >= 3 ? " ✓" : "");
            }
            if (id == "BIO_RESEARCH" || id == "SPACE_PIONEER")
            {
                string targetCo = id == "BIO_RESEARCH" ? "BIO" : "SPACE";
                int shares = all.FirstOrDefault(h => h.companyId == targetCo)?.shares ?? 0;
                return targetCo + " " + shares + "/15주" + (shares > StockRules.PersonalLimit ? " ✓" : "");
            }
            if (id == "CONCENTRATION")
            {
                int maxShares = all.Where(h => h.companyId != "BANK").Select(h => h.shares).DefaultIfEmpty(0).Max();
                return "최대 " + maxShares + "/12주" + (maxShares > StockRules.PersonalLimit ? " ✓" : "");
            }
            return "효과 적용 중";
        }

        private static Sprite _progressRing;
        private static Sprite ProgressRing
        {
            get
            {
                if (_progressRing != null) return _progressRing;
                const int size = 128;
                const float outer = 62f;
                const float inner = 49f;
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.DontSave
                };
                var pixels = new Color32[size * size];
                Vector2 center = new Vector2(size * .5f, size * .5f);
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float distance = Vector2.Distance(new Vector2(x + .5f, y + .5f), center);
                    float alpha = Mathf.Clamp01(Mathf.Min(outer - distance, distance - inner) + 1f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
                texture.SetPixels32(pixels);
                texture.Apply();
                _progressRing = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
                _progressRing.hideFlags = HideFlags.DontSave;
                return _progressRing;
            }
        }

        private void UpdateBanner()
        {
            // 공용 정보 차례 안내가 같은 자리에 떠 있으면 알림은 잠시 기다린다(바탕이 없어 글자가 겹치지 않게)
            if (_turnNotice != null && _turnNotice.gameObject.activeSelf) { _bannerGroup.alpha = 0f; return; }
            if (_bannerLeft <= 0f && _bannerQueue.Count > 0)
            {
                _bannerText.text = _bannerQueue.Dequeue();
                FitBox(_bannerBox, _bannerText);
                _bannerLeft = _bannerQueue.Count > 2 ? 1.5f : BannerSeconds; // 밀려 있으면 빨리 넘김
            }
            if (_bannerLeft > 0f)
            {
                _bannerLeft -= Time.unscaledDeltaTime;
                _bannerGroup.alpha = Mathf.Clamp01(_bannerLeft / 0.4f);
            }
            else
            {
                _bannerGroup.alpha = 0f;
            }
        }

        // ------------------------------------------------------------------
        // 동작
        // ------------------------------------------------------------------

        /// <summary>교환 턴 동안은 위쪽 안내 띠가 가려지지 않게 일반 알림을 띄우지 않는다(오류 알림은 띄움).</summary>
        private bool SwapQuiet => Store.Public?.swapTurn == true && (Store.Public.phase == Protocol.Info || Store.Public.phase == Protocol.Investment || Store.Public.phase == Protocol.Reveal);
        private static float SwapCeremonySeconds(Scoreboard board) => 1.2f + board.rows.Count(r => r != null && !string.IsNullOrEmpty(r.swapAccountId)) * 1.3f + 4.5f;

        public void ShowBanner(string message) { if (!SwapQuiet) ShowBannerAlways(message); }
        public void ShowBannerAlways(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            _bannerQueue.Enqueue(message);
        }

        private void ClearBanners()
        {
            _bannerQueue.Clear(); _bannerLeft = 0f;
            _bannerText.text = ""; _bannerGroup.alpha = 0f;
        }

        /// <summary>0 = 매수 창, 1 = 정보 구매 창.</summary>
        private bool _zoomFromTrade;
        public void ShowPage(int index)
        {
            _pageTarget = Mathf.Clamp01(index);
            if (index == 0) _zoomFromTrade = false;
            if (_pageTarget < .5f) _infoPage?.Collapse();
        }

        private void OnDoneClicked()
        {
            var status = _c.CompleteStep();
            if (status == CommandStatus.Sent && Store.Public?.developerMode != true)
                ShowBanner(Store.Public?.phase == Protocol.Investment ? Palette.GoodText("주문을 확정했습니다.") : Palette.GoodText("완료했습니다.") + " 다른 참가자를 기다립니다.");
        }

        // ------------------------------------------------------------------
        // 팝업(마우스 올림)
        // ------------------------------------------------------------------

        internal void ShowPlayerPopup(RankRow row, RectTransform slot)
        {
            if (row == null) return;
            _popupPlayerId = row.PlayerId;
            _popupAnchor = slot;
            bool stock = Store.Public?.stockSystem == true;
            var popup = OpenPopup(stock ? new Vector2(460, 540) : new Vector2(320, 230));
            PositionNextTo(popup, slot, rightSide: true);

            var r = row.Score;
            if (stock)
            {
                ShowStockPlayerPopup(popup, row, r);
                return;
            }
            string displayName = string.IsNullOrEmpty(row.Name) ? row.PlayerId : row.Name;
            string title = "<b>" + displayName + "</b>";
            string body = r == null
                ? "\n<color=#B39C74>아직 정산 결과가 없습니다.</color>"
                : "\n이번 턴 수익률  <b><color=#" + ColorUtility.ToHtmlStringRGB(Palette.ForBps(r.turnReturnBps)) + ">" + DisplayFormat.Percent(r.turnReturnBps) + "</color></b>"
                  + "\n누적 손익  <b>" + DisplayFormat.SignedMoney(r.cumulativeProfit) + "</b>   ·   누적 수익률  <b>" + DisplayFormat.Percent(r.cumulativeReturnBps) + "</b>"
                  + "\n총자산  <b>" + DisplayFormat.Money(r.totalAssets) + "</b>";
            if (stock)
            {
                var augments = Store.Public.players?.FirstOrDefault(p => p.playerId == row.PlayerId)?.augments ?? System.Array.Empty<string>();
                body += "\n\n<b>보유 증강 (" + augments.Length + "/1)</b>\n" + (augments.Length == 0 ? "선택한 증강이 없습니다." :
                    string.Join("\n\n", augments.Select(id => StockRules.Category(id) + "\n<b>" + StockRules.Name(id) + "</b> · " + StockRules.Description(id))));
            }
            var text = UiKit.Label(popup, title + body, 14, Palette.Text, TextAnchor.UpperLeft);
            UiKit.Stretch(text.rectTransform, 14, 10, 14, stock ? 112 : (r?.returnHistory?.Length > 0 ? 112 : 10));

            if (stock)
            {
                var augmentIds = Store.Public.players?.FirstOrDefault(p => p.playerId == row.PlayerId)?.augments ?? System.Array.Empty<string>();
                float gap = 84f;
                float start = -(augmentIds.Length - 1) * gap * 0.5f;
                for (int i = 0; i < augmentIds.Length; i++)
                {
                    var artwork = AugmentArtwork.Create(popup, augmentIds[i], 72);
                    UiKit.Place(artwork, new Vector2(.5f, 0), new Vector2(.5f, 0), new Vector2(start + i * gap, 20), new Vector2(72, 72));
                }
            }

            if (r?.returnHistory != null && r.returnHistory.Length > 0)
                AddTrendChart(popup, new[] { r }, new Vector2(14, stock ? 108 : 12), 92);
        }

        private void ShowStockPlayerPopup(RectTransform popup, RankRow row, ScoreRow score)
        {
            string displayName = string.IsNullOrEmpty(row.Name) ? row.PlayerId : row.Name;
            string title = "<b>" + displayName + "</b>";
            string summary;
            if (row.SwapReturnBps.HasValue)
                summary = "\n조종 계좌 <b>" + LiveScreenModels.Name(Store.Public, row.AccountId) + "</b>"
                    + "\n이번 견제 턴 누적 수익률 <b>" + DisplayFormat.Percent(row.SwapReturnBps.Value) + "</b>"
                    + "\n운용 중인 자산 <b>" + DisplayFormat.Money(row.DisplayAssets) + "</b>";
            else if (score == null && row.LiveAssets.HasValue)
            {
                long liveAssets = row.LiveAssets.Value;
                long cumulativeProfit = liveAssets - StockRules.InitialAssets;
                double returnBps = StockRules.InitialAssets <= 0 ? 0d
                    : (double)cumulativeProfit * 10000d / StockRules.InitialAssets;
                int cumulativeReturnBps = returnBps <= int.MinValue ? int.MinValue
                    : returnBps >= int.MaxValue ? int.MaxValue : (int)returnBps;
                summary = "\n누적 손익 <b>" + DisplayFormat.SignedMoney(cumulativeProfit) + "</b> · 누적 수익률 <b>"
                    + DisplayFormat.Percent(cumulativeReturnBps) + "</b>"
                    + "\n총자산 <b>" + DisplayFormat.Money(liveAssets) + "</b>";
            }
            else
                summary = score == null && !row.LiveAssets.HasValue
                ? "\n<color=#7A6748>아직 정산 결과가 없습니다.</color>"
                : "\n이번 턴 수익률 <b><color=#" + ColorUtility.ToHtmlStringRGB(Palette.ForBps(score.turnReturnBps)) + ">" + DisplayFormat.Percent(score.turnReturnBps) + "</color></b>"
                  + "\n누적 손익 <b>" + DisplayFormat.SignedMoney(score.cumulativeProfit) + "</b> · 누적 수익률 <b>" + DisplayFormat.Percent(score.cumulativeReturnBps) + "</b>"
                  + "\n총자산 <b>" + DisplayFormat.Money(score.totalAssets) + "</b>";
            ;
            if (score != null && (score.turnBaseProfit != 0 || score.augmentBonus != 0))
                summary += "\n기본 수익 <b>" + DisplayFormat.SignedMoney(score.turnBaseProfit) + "</b> · 증강 보너스 <b>" + DisplayFormat.SignedMoney(score.augmentBonus) + "</b> (" + DisplayFormat.Percent(score.augmentBonusReturnBps) + ")";
            else if (score == null && row.AugmentProgress != null)
            {
                long estimatedBonus = row.RealizedAugmentBonus + row.AugmentProgress.Sum(h => h.estimatedAugmentBonus);
                int estimatedBps = StockRules.InitialAssets == 0 ? 0 : (int)(estimatedBonus * 10000L / StockRules.InitialAssets);
                if (estimatedBonus != 0)
                {
                    string bonusLabel = row.RealizedAugmentBonus != 0 && row.AugmentProgress.All(h => h.estimatedAugmentBonus == 0)
                        ? "증강 보너스" : "예상 증강 보너스";
                    summary += "\n" + bonusLabel + " <b>" + DisplayFormat.SignedMoney(estimatedBonus) + "</b> (" + DisplayFormat.Percent(estimatedBps) + ")";
                }
            }
            var summaryText = UiKit.Label(popup, title + summary, 14, Palette.Text, TextAnchor.UpperLeft);
            // 총자산 아래에 바로 증강 영역이 이어지도록 요약 영역의 하단 여백을 줄입니다.
            UiKit.Stretch(summaryText.rectTransform, 14, 10, 14, 130);

            var augmentIds = Store.Public.players?.FirstOrDefault(p => p.playerId == (row.AccountId ?? row.PlayerId))?.augments ?? System.Array.Empty<string>();
            var heading = UiKit.Label(popup, "<b>보유 증강 (" + augmentIds.Length + "/1)</b>", 14, Palette.Text, TextAnchor.UpperLeft);
            UiKit.Place(heading.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(14, -134), new Vector2(300, 24));

            for (int i = 0; i < augmentIds.Length; i++)
            {
                string id = augmentIds[i];
                var item = UiKit.Panel(popup, "PlayerAugment_" + id, Palette.Card, rounded: true);
                var itemTransform = item.rectTransform;
                itemTransform.anchorMin = new Vector2(0, 1);
                itemTransform.anchorMax = new Vector2(1, 1);
                itemTransform.pivot = new Vector2(.5f, 1);
                float top = 162 + i * 152;
                itemTransform.offsetMin = new Vector2(14, -top - 136);
                itemTransform.offsetMax = new Vector2(-14, -top);

                var artwork = AugmentArtwork.Create(item.transform, id, 82);
                UiKit.Place(artwork, new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(8, 0), new Vector2(82, 82));
                string progress = AugmentProgressLine(id, row.AugmentProgress);
                var detail = UiKit.Label(item.transform,
                    StockRules.Category(id) + "\n<b>" + StockRules.Name(id) + "</b>\n" + progress + "\n" + StockRules.Description(id),
                    13, Palette.Text, TextAnchor.MiddleLeft);
                UiKit.Stretch(detail.rectTransform, 104, 8, 8, 8);
            }

            if (augmentIds.Length == 0)
            {
                var none = UiKit.Label(popup, "선택한 증강이 없습니다.", 13, Palette.SubText, TextAnchor.UpperLeft);
                UiKit.Place(none.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(14, -162), new Vector2(300, 24));
            }

            if (score?.returnHistory != null && score.returnHistory.Length > 0)
                AddTrendChart(popup, new[] { score }, new Vector2(14, 14), 92);
        }

        private void ShowAllPlayersPopup(RectTransform anchor)
        {
            var popup = OpenPopup(new Vector2(380, 250));
            PositionNextTo(popup, anchor, rightSide: false);
            var board = Store.Scoreboard;

            var title = UiKit.Label(popup, "<b>플레이어별 수익률 추이</b>   <size=12>클릭: 내 고유능력 상태 보기</size>", 14, Palette.Text, TextAnchor.UpperLeft);
            UiKit.Stretch(title.rectTransform, 14, 10, 14, 10);

            if (board?.rows == null || board.rows.Length == 0)
            {
                var none = UiKit.Label(popup, "아직 정산 결과가 없습니다.", 14, Palette.SubText);
                UiKit.Stretch(none.rectTransform, 14, 40, 14, 14);
                return;
            }

            var legend = string.Join("    ", board.rows.OrderBy(r => r.playerId).Select(r =>
                "<color=#" + ColorUtility.ToHtmlStringRGB(Palette.Player(r.playerId)) + ">■</color> " + LiveScreenModels.Name(Store.Public, r.playerId) + " " + DisplayFormat.Percent(r.cumulativeReturnBps)));
            var legendText = UiKit.Label(popup, legend, 12, Palette.Text, TextAnchor.UpperLeft);
            UiKit.Stretch(legendText.rectTransform, 14, 34, 14, 10);
            AddTrendChart(popup, board.rows, new Vector2(14, 14), 160);
        }

        private void AddTrendChart(RectTransform popup, IEnumerable<ScoreRow> rows, Vector2 margin, float height)
        {
            var list = rows.ToList();
            int maxAbs = 1000;
            int maxTurn = 10;
            foreach (var r in list)
                foreach (var p in r.returnHistory ?? new ReturnPoint[0])
                {
                    maxAbs = Mathf.Max(maxAbs, Mathf.Abs(p.returnBps));
                    maxTurn = Mathf.Max(maxTurn, p.turn);
                }
            float range = maxAbs * 1.2f;

            var rt = UiKit.Rect(popup, "Trend");
            rt.anchorMin = new Vector2(0, 0);
            rt.anchorMax = new Vector2(1, 0);
            rt.pivot = new Vector2(0.5f, 0);
            rt.offsetMin = new Vector2(margin.x + 30, margin.y + 12);
            rt.offsetMax = new Vector2(-margin.x, margin.y + height);
            var chart = rt.gameObject.AddComponent<LineChartGraphic>();
            chart.SetRange(0, maxTurn, -range, range);
            chart.AddHLine(0, Palette.Grid);
            foreach (var r in list)
            {
                var pts = (r.returnHistory ?? new ReturnPoint[0]).Where(p => p != null && p.turn > 0).OrderBy(p => p.turn).Select(p => new Vector2(p.turn, p.returnBps)).ToList();
                pts.Insert(0, Vector2.zero); // 시작 지점: 0턴 0%
                chart.AddSeries(pts, Palette.Player(r.playerId), 2.5f, 5f);
            }

            var top = UiKit.Label(rt, DisplayFormat.Percent((int)range), 9, Palette.SubText, TextAnchor.UpperRight);
            UiKit.Place(top.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(-2, 0), new Vector2(40, 12));
            var bottom = UiKit.Label(rt, DisplayFormat.Percent(-(int)range), 9, Palette.SubText, TextAnchor.LowerRight);
            UiKit.Place(bottom.rectTransform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(-2, 0), new Vector2(40, 12));
            var xLabel = UiKit.Label(rt, "0턴" + new string(' ', 40) + maxTurn + "턴", 9, Palette.SubText, TextAnchor.UpperCenter);
            UiKit.Place(xLabel.rectTransform, new Vector2(0.5f, 0), new Vector2(0.5f, 1), new Vector2(0, -1), new Vector2(300, 12));
        }

        private RectTransform OpenPopup(Vector2 size)
        {
            UiKit.Clear(_popup);
            _dim.gameObject.SetActive(true);
            _dim.transform.SetAsLastSibling();
            _popup.SetAsLastSibling();
            _popup.gameObject.SetActive(true);

            var shadow = UiKit.Panel(_popup, "Shadow", new Color(0, 0, 0, 0.25f), rounded: true);
            UiKit.Stretch(shadow.rectTransform, -3, -1, -3, -5);
            var panel = UiKit.Panel(_popup, "Panel", Palette.Card, rounded: true);
            UiKit.Stretch(panel.rectTransform);
            _popup.sizeDelta = size;
            return panel.rectTransform;
        }

        private void PositionNextTo(RectTransform popup, RectTransform target, bool rightSide)
        {
            // 대상의 화면 위치를 Screen 좌표계로 옮겨 옆에 붙인다.
            var corners = new Vector3[4];
            target.GetWorldCorners(corners);
            var local = ScreenRect.InverseTransformPoint(rightSide ? corners[2] : corners[1]); // 오른쪽 위 / 왼쪽 위
            _popup.anchorMin = _popup.anchorMax = new Vector2(0.5f, 0.5f);
            _popup.pivot = rightSide ? new Vector2(0, 1) : new Vector2(1, 0);
            var pos = new Vector2(local.x + (rightSide ? 10 : -10), local.y);
            if (!rightSide) pos.y = ScreenRect.InverseTransformPoint(corners[0]).y; // 왼쪽 아래 기준으로 위로 펼침
            // 화면 밖으로 나가지 않게 보정
            var half = ScreenRect.rect.size * 0.5f;
            if (rightSide) pos.y = Mathf.Clamp(pos.y, -half.y + _popup.sizeDelta.y + 8, half.y - 8);
            _popup.anchoredPosition = pos;
        }

        internal void HidePopup()
        {
            _popupPlayerId = null;
            _popupAnchor = null;
            _dim.gameObject.SetActive(false);
            _popup.gameObject.SetActive(false);
        }

        private void RefreshOpenPlayerPopup()
        {
            if (_popup == null || !_popup.gameObject.activeSelf || string.IsNullOrEmpty(_popupPlayerId) || _popupAnchor == null)
                return;
            var row = RankRows().FirstOrDefault(r => r.PlayerId == _popupPlayerId);
            if (row == null) { HidePopup(); return; }
            ShowPlayerPopup(row, _popupAnchor);
        }
    }

    internal sealed class RankRow
    {
        public string PlayerId;
        public string AccountId;
        public int? SwapReturnBps;
        public string Name;
        public int Rank;
        public bool Connected = true;
        public ScoreRow Score;
        public long? LiveAssets;
        public PortfolioHolding[] AugmentProgress;
        public long RealizedAugmentBonus;
        public bool HasAssets => LiveAssets.HasValue || Score != null;
        public long DisplayAssets => LiveAssets ?? Score?.totalAssets ?? 0;
    }

    internal sealed class RankSlot
    {
        private readonly int _index;
        private readonly Image _frame, _border, _inner, _icon, _iconFrame;
        public static readonly Color MineFrame = new Color32(0xFF, 0x3B, 0x3B, 0xFF); // 내 칸 = 빨간 테두리
        private readonly Text _text, _assets, _rank, _rankDelta;
        private readonly RectTransform _rt;
        private RankRow _row;
        private string _delta = "";

        // 도트 테마(레퍼런스): 가로로 긴 상자 = 왼쪽 플레이어 얼굴 아이콘 + 이름(굵게) + 아래 작은 줄(총자산), 오른쪽 위 순위
        public static Vector2 PositionOf(int index) => new Vector2(0, -66 - index * 74);

        public RankSlot(RectTransform column, int index, TabletView owner)
        {
            _index = index;
            var bg = UiKit.Panel(column, "RankSlot" + (index + 1), Palette.CardBorder, rounded: true, raycast: true);
            _frame = bg;
            _rt = bg.rectTransform;
            UiKit.Place(_rt, new Vector2(0.5f, 1), new Vector2(0.5f, 1), PositionOf(index), new Vector2(140, 66));
            _border = UiKit.Panel(_rt, "Fill", Palette.Card, rounded: true);
            UiKit.Stretch(_border.rectTransform, 2, 2, 2, 2);
            var inner = UiKit.Panel(_rt, "Inner", Color.clear);
            _inner = inner;
            UiKit.Stretch(inner.rectTransform, 2, 2, 2, 2);

            // 얼굴 아이콘(플레이어 색으로 물든 도트 얼굴) + 어두운 받침
            var iconBack = UiKit.Panel(inner.transform, "IconBack", new Color32(0x1A, 0x12, 0x0C, 0xFF), rounded: true);
            UiKit.Place(iconBack.rectTransform, new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(8, 0), new Vector2(36, 36));
            _iconFrame = iconBack;
            _icon = UiKit.Panel(iconBack.transform, "PlayerFace", Color.white);
            _icon.sprite = UiKit.PixelFace; _icon.preserveAspect = true;
            UiKit.Stretch(_icon.rectTransform, 3, 3, 3, 3);

            // 이름(굵게) + 연결 끊김
            _text = UiKit.Label(inner.transform, "", 15, Palette.Text, TextAnchor.LowerLeft, FontStyle.Bold);
            _text.horizontalOverflow = HorizontalWrapMode.Overflow;
            _text.rectTransform.anchorMin = new Vector2(0, .5f); _text.rectTransform.anchorMax = new Vector2(1, 1);
            _text.rectTransform.offsetMin = new Vector2(52, 0); _text.rectTransform.offsetMax = new Vector2(-4, -6);
            // 순위(오른쪽 위, 작게)
            _rank = UiKit.Label(inner.transform, "", 11, Palette.SubText, TextAnchor.UpperRight);
            _rank.horizontalOverflow = HorizontalWrapMode.Overflow;
            _rank.rectTransform.anchorMin = new Vector2(1, 1); _rank.rectTransform.anchorMax = new Vector2(1, 1);
            _rank.rectTransform.pivot = new Vector2(1, 1);
            _rank.rectTransform.anchoredPosition = new Vector2(-32, -4); _rank.rectTransform.sizeDelta = new Vector2(34, 14);
            _rankDelta = UiKit.Label(inner.transform, "", 11, Palette.SubText, TextAnchor.UpperRight);
            _rankDelta.horizontalOverflow = HorizontalWrapMode.Overflow;
            _rankDelta.rectTransform.anchorMin = new Vector2(1, 1); _rankDelta.rectTransform.anchorMax = new Vector2(1, 1);
            _rankDelta.rectTransform.pivot = new Vector2(1, 1);
            _rankDelta.rectTransform.anchoredPosition = new Vector2(-6, -4); _rankDelta.rectTransform.sizeDelta = new Vector2(26, 14);
            // 아래 작은 줄: 총자산
            _assets = UiKit.Label(inner.transform, "", 11, Palette.SubText, TextAnchor.UpperLeft);
            _assets.name = "RankAssets";
            _assets.horizontalOverflow = HorizontalWrapMode.Overflow;
            _assets.rectTransform.anchorMin = new Vector2(0, 0); _assets.rectTransform.anchorMax = new Vector2(1, .5f);
            _assets.rectTransform.offsetMin = new Vector2(52, 4); _assets.rectTransform.offsetMax = new Vector2(-4, -2);

            // 플레이어 칸을 클릭해서 팝업을 고정하지 않고, 마우스가 칸 위에 있을 때만 표시합니다.
            // 칸에서 마우스가 벗어나면 즉시 숨겨서 이전처럼 팝업이 화면에 남지 않게 합니다.
            UiKit.Hover(bg.gameObject, () => owner.ShowPlayerPopup(_row, _rt), owner.HidePopup);
        }

        /// <param name="fromIndex">이번에 순서가 바뀌었으면 이 플레이어가 있던 칸 번호, 아니면 -1</param>
        /// <param name="prevAssets">직전에 보여 준 총자산(없으면 null → 세는 효과 없음)</param>
        public void Set(RankRow row, string localPlayerId, int fromIndex = -1, long? prevAssets = null, float delay = 0f)
        {
            bool samePlayer = _row != null && row != null && _row.PlayerId == row.PlayerId;
            if (_row != null && (!samePlayer || row == null)) RankRiseFlameFx.Stop(_iconFrame.rectTransform);
            _row = row;
            _rt.gameObject.SetActive(row != null);
            if (row == null) return;

            if (fromIndex >= 0 && fromIndex != _index)
            {
                bool up = fromIndex > _index;
                _delta = up ? " <color=#FF4D4F>▲" + (fromIndex - _index) + "</color>" : " <color=#3D8BFF>▼" + (_index - fromIndex) + "</color>";
                if (up) _rt.SetAsLastSibling(); // 올라오는 칸이 위에 보이게
                UiAnim.Slide(_rt, PositionOf(fromIndex), PositionOf(_index), UiAnim.SlideSeconds, delay);
                if (up) {
                    UiAnim.Pulse(_rt, delay + UiAnim.SlideSeconds * 0.8f, 1.1f);
                    if (row.PlayerId == localPlayerId) RankRiseFlameFx.Play(_iconFrame.rectTransform, delay + UiAnim.SlideSeconds * 0.75f);
                }
                else if (row.PlayerId == localPlayerId) RankRiseFlameFx.Stop(_iconFrame.rectTransform);
            }
            else if (fromIndex >= 0 || !samePlayer) _delta = "";

            // 누구인지는 왼쪽 얼굴 아이콘 색으로 구분
            _icon.color = Palette.Player(row.PlayerId);
            _rank.text = row.Rank > 0 ? row.Rank + "등" : "";
            _rankDelta.text = _delta;
            string dot = "<color=#" + ColorUtility.ToHtmlStringRGB(Palette.Player(row.PlayerId)) + ">●</color> ";
            _text.text = dot + (string.IsNullOrEmpty(row.Name) ? row.PlayerId : row.Name)
                + (row.Connected ? "" : " " + Palette.BadText("<size=10>끊김</size>"));
            // 나는 빨간 테두리(조금 더 두껍게)로 표시한다.
            bool mine = row.PlayerId == localPlayerId;
            _frame.color = mine ? MineFrame : Palette.CardBorder;
            float edge = mine ? 3 : 2;
            UiKit.Stretch(_border.rectTransform, edge, edge, edge, edge);
            UiKit.Stretch(_inner.rectTransform, edge, edge, edge, edge);
            _border.color = Palette.Card;
            if (row.SwapReturnBps.HasValue)
            {
                int rate = row.SwapReturnBps.Value;
                _assets.text = rate <= 0 ? "누적 손실 " + DisplayFormat.Percent(-rate, false) : "상승 " + DisplayFormat.Percent(rate);
                return;
            }
            if (row.LiveAssets.HasValue)
            {
                long liveNow = row.LiveAssets.Value;
                UiAnim.Count(_assets, prevAssets ?? liveNow, liveNow, v => DisplayFormat.Money(v), UiAnim.CountSeconds, delay);
                return;
            }
            if (row.Score == null) { _assets.text = row.Connected ? "대기 중" : Palette.BadText("연결 끊김"); return; }
            long now = row.DisplayAssets;
            UiAnim.Count(_assets, prevAssets ?? now, now, v => DisplayFormat.Money(v), UiAnim.CountSeconds, delay);
        }
    }

    /// <summary>본인 순위가 상승할 때만 카드 외곽에 표시되는 청색 화염 효과.</summary>
    internal sealed class RankRiseFlameFx : MonoBehaviour
    {
        private static Sprite _auraSprite;
        private Image _aura;
        private readonly List<Image> _lightning = new List<Image>();
        private float _elapsed;
        private static readonly Vector2[] LightningPoints = {
            new Vector2(-14, 12), new Vector2(-9, 16),
            new Vector2(14, 11), new Vector2(10, 16),
            new Vector2(-14, -10), new Vector2(-8, -15),
            new Vector2(14, -11), new Vector2(9, -15)
        };
        private static readonly float[] LightningAngles = { 32f, -48f, -32f, 48f, -42f, 38f, 42f, -38f };

        public static void Play(RectTransform target, float delay)
        {
            var old = target.GetComponent<RankRiseFlameFx>();
            if (old != null) Destroy(old);
            var fx = target.gameObject.AddComponent<RankRiseFlameFx>();
            fx._elapsed = -delay;
            fx.Build(target);
        }

        public static void Stop(RectTransform target)
        {
            var fx = target != null ? target.GetComponent<RankRiseFlameFx>() : null;
            if (fx != null) Destroy(fx);
        }

        private void Build(RectTransform target)
        {
            if (_auraSprite == null)
            {
                var texture = Resources.Load<Texture2D>("UI/blue_aura");
                if (texture != null)
                {
                    _auraSprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                        new Vector2(0.5f, 0.5f), 100f);
                    _auraSprite.name = "RankRiseBlueAura";
                }
            }

            if (_auraSprite != null)
            {
                _aura = UiKit.Panel(target, "RankRiseBlueAura", Color.white, rounded: false, raycast: false);
                _aura.sprite = _auraSprite;
                _aura.preserveAspect = true;
                UiKit.Place(_aura.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(1, 3), new Vector2(64, 64));
                _aura.transform.SetAsFirstSibling();
            }

            for (int i = 0; i < LightningPoints.Length; i++)
            {
                var bolt = UiKit.Panel(target, "RankRiseLightning" + i,
                    new Color(0.52f, 0.9f, 1f, 0f), rounded: true, raycast: false);
                UiKit.Place(bolt.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    LightningPoints[i], new Vector2(2.2f, 7f));
                bolt.rectTransform.localRotation = Quaternion.Euler(0, 0, LightningAngles[i]);
                bolt.transform.SetAsLastSibling();
                _lightning.Add(bolt);
            }
        }

        private void Update()
        {
            _elapsed += Time.unscaledDeltaTime;
            if (_elapsed < 0) return;
            float fade = Mathf.Clamp01(_elapsed / 0.35f);
            if (_aura != null)
            {
                _aura.color = new Color(0.9f, 0.98f, 1f, fade * 0.9f);
            }
            for (int i = 0; i < _lightning.Count; i++)
            {
                var bolt = _lightning[i];
                if (bolt == null) continue;
                float phase = _elapsed * (7.5f + i * 0.35f) + i * 1.9f;
                float flicker = Mathf.Pow((Mathf.Sin(phase) + 1f) * 0.5f, 4f);
                float driftX = Mathf.Sin(_elapsed * (1.8f + i * 0.12f) + i) * 1.1f;
                float driftY = Mathf.Cos(_elapsed * (2.2f + i * 0.09f) + i * 0.7f) * 0.8f;
                bolt.color = new Color(0.52f, 0.9f, 1f, fade * (0.08f + flicker * 0.92f));
                bolt.rectTransform.anchoredPosition = LightningPoints[i] + new Vector2(driftX, driftY);
                bolt.rectTransform.localRotation = Quaternion.Euler(0, 0,
                    LightningAngles[i] + Mathf.Sin(_elapsed * 2.4f + i) * 8f);
            }
        }

        private void OnDestroy()
        {
            if (_aura != null) Destroy(_aura.gameObject);
            foreach (var bolt in _lightning) if (bolt != null) Destroy(bolt.gameObject);
        }
    }
}
