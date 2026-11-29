// [실험] 그래프 그리기 턴 화면.
// - DrawTurnPanel: 그리기 단계. 마우스로 끌어서 30일 그래프를 그리고 '이 그림으로 제출'.
// - DrawFx.Gallery: 정보 탐색이 시작되면 그림 4장(A~D, 누가 그렸는지 모름, 1~25일만)을 크게 보여 준다. 띠의 '그림 보기'로 다시 열 수 있다.
// - DrawFx.Reveal: 시장 공개 때 정답 발표(어느 기업 = 누구의 그림) + 그림과 실제 주가 겹쳐 보기.
// 값과 판정은 모두 서버(DrawRules·IDrawMarket). 여기서는 보여 주기와 입력만 한다.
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
    /// <summary>끌어서 그리는 칸. 하루에 한 점, 빠르게 끌어도 지나간 날은 사이 값으로 채운다.</summary>
    public sealed class DrawPad : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        private readonly int?[] _points = new int?[DrawRules.Days + 1];
        private LineChartGraphic _chart;
        private RectTransform _rect;
        private int _lastDay = -1;
        public Action Changed;
        public bool Locked;

        public static DrawPad Create(RectTransform parent)
        {
            var hit = UiKit.Panel(parent, "DrawPad", new Color(0, 0, 0, 0.001f), raycast: true);
            UiKit.Stretch(hit.rectTransform);
            var chartRoot = UiKit.Rect(hit.transform, "DrawChart");
            UiKit.Stretch(chartRoot);
            var pad = hit.gameObject.AddComponent<DrawPad>();
            pad._rect = hit.rectTransform;
            pad._chart = chartRoot.gameObject.AddComponent<LineChartGraphic>();
            pad._points[0] = 0;
            pad.Redraw();
            return pad;
        }

        public bool HasDrawing => _points.Skip(1).Any(p => p.HasValue);

        public void Clear()
        {
            for (int d = 1; d <= DrawRules.Days; d++) _points[d] = null;
            Redraw(); Changed?.Invoke();
        }

        public void Load(int[] points)
        {
            if (!DrawRules.IsValid(points)) return;
            for (int d = 1; d <= DrawRules.Days; d++) _points[d] = points[d];
            Redraw();
        }

        /// <summary>제출할 그림: 안 그린 날은 앞뒤 점 사이 값, 마지막 점 뒤는 그 값 그대로.</summary>
        public int[] Filled() => Fill(_points);

        public static int[] Fill(int?[] points)
        {
            var result = new int[DrawRules.Days + 1];
            int prevDay = 0, prevValue = 0;
            for (int d = 1; d <= DrawRules.Days; d++)
            {
                if (points[d].HasValue) { result[d] = points[d].Value; prevDay = d; prevValue = points[d].Value; continue; }
                int next = Enumerable.Range(d + 1, DrawRules.Days - d).FirstOrDefault(k => points[k].HasValue);
                result[d] = next == 0 ? prevValue : prevValue + (points[next].Value - prevValue) * (d - prevDay) / (next - prevDay);
            }
            return result;
        }

        public void OnPointerDown(PointerEventData e) { _lastDay = -1; Paint(e); }
        public void OnDrag(PointerEventData e) => Paint(e);
        public void OnPointerUp(PointerEventData e) { _lastDay = -1; Changed?.Invoke(); }

        private void Paint(PointerEventData e)
        {
            if (Locked || _rect == null) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_rect, e.position, e.pressEventCamera, out var local)) return;
            var r = _rect.rect;
            float fx = Mathf.Clamp01((local.x - r.xMin) / Mathf.Max(1f, r.width)), fy = Mathf.Clamp01((local.y - r.yMin) / Mathf.Max(1f, r.height));
            int day = Mathf.Clamp(Mathf.RoundToInt(fx * DrawRules.Days), 1, DrawRules.Days);
            int value = Mathf.Clamp(Mathf.RoundToInt((fy * 2f - 1f) * DrawRules.Scale), -DrawRules.Scale, DrawRules.Scale);
            if (_lastDay > 0 && _lastDay != day && _points[_lastDay].HasValue)
            {
                int from = _points[_lastDay].Value, step = day > _lastDay ? 1 : -1;
                for (int d = _lastDay + step; d != day; d += step)
                    _points[d] = from + (value - from) * (d - _lastDay) / (day - _lastDay);
            }
            _points[day] = value; _lastDay = day;
            Redraw();
        }

        private void Redraw()
        {
            if (_chart == null) return;
            DrawFx.Grid(_chart, true);
            if (!HasDrawing) return;
            var filled = Filled();
            _chart.AddSeries(Enumerable.Range(0, DrawRules.Days + 1).Select(d => new Vector2(d, filled[d])).ToList(), Palette.Accent, 3f);
            _chart.AddSeries(Enumerable.Range(1, DrawRules.Days).Where(d => _points[d].HasValue).Select(d => new Vector2(d, _points[d].Value)).ToList(),
                new Color(1, 1, 1, 0.5f), 0f, 4f);
        }
    }

    /// <summary>그리기 단계 화면(StockSystemPage 안). 같은 단계에서는 다시 만들지 않아 그리던 그림이 지워지지 않는다.</summary>
    public sealed class DrawTurnPanel
    {
        private readonly GameClientController _c;
        private DrawPad _pad;
        private Text _status;
        private Button _submit;
        private int[] _sent;
        private bool _autoSent;
        public string Key { get; private set; }

        public DrawTurnPanel(GameClientController controller) { _c = controller; }

        public void Build(RectTransform root, string key)
        {
            Key = key; _sent = null; _autoSent = false;
            var s = _c.Store.Public;
            var title = UiKit.Label(root, "<b>그래프 그리기</b>  <size=15>" + s.turn + "턴 이벤트</size>", 24, Palette.Text, TextAnchor.UpperLeft);
            UiKit.Stretch(title.rectTransform, 8, 2, 8, 0); title.rectTransform.anchorMin = new Vector2(0, 1); title.rectTransform.offsetMin = new Vector2(8, -34);
            var rule = UiKit.Label(root, "이번 턴 주가를 직접 그려 보세요. 4장 중 <b>1장</b>이 몰래 뽑혀 6개 기업 중 <b>1곳</b>의 실제 주가가 됩니다.\n"
                + "그림은 이름 없이 모두에게 공개되지만 <b>1~" + DrawRules.VisibleDays + "일만</b> 보입니다. <color=#E8892B><b>26~30일 결말은 그린 사람만</b></color> 압니다.",
                14, Palette.SubText, TextAnchor.UpperLeft);
            UiKit.Stretch(rule.rectTransform); rule.rectTransform.anchorMin = new Vector2(0, 1); rule.rectTransform.offsetMin = new Vector2(8, -78); rule.rectTransform.offsetMax = new Vector2(-8, -36);

            var frame = UiKit.Panel(root, "DrawFrame", Palette.Card, rounded: true);
            UiKit.Stretch(frame.rectTransform, 40, 84, 8, 56);
            UiKit.AddFrame(frame, Palette.CardBorder);
            var area = UiKit.Rect(frame.transform, "DrawArea"); UiKit.Stretch(area, 10, 10, 10, 22);
            _pad = DrawPad.Create(area);
            _pad.Changed = RefreshStatus;
            if (DrawRules.IsValid(_c.Store.View?.drawing) && s.draw?.submittedIds?.Contains(_c.LocalPlayerId) == true)
            { _pad.Load(_c.Store.View.drawing); _sent = (int[])_c.Store.View.drawing.Clone(); }
            DrawFx.AxisLabels(frame.rectTransform, area, true);

            var clear = UiKit.Button(root, "지우기", 14, Palette.AccentSoft, Palette.Accent, () => { _pad.Clear(); });
            clear.name = "ClearDrawing";
            UiKit.Place((RectTransform)clear.transform, new Vector2(0, 0), new Vector2(0, 0), new Vector2(40, 10), new Vector2(110, 36));
            foreach (var preset in new[] { ("급등", 0), ("V자", 1), ("결말 급락", 2) })
            {
                int kind = preset.Item2;
                var b = UiKit.Button(root, preset.Item1, 13, Palette.Card, Palette.Text, () => { _pad.Load(Preset(kind)); RefreshStatus(); });
                b.name = "DrawPreset_" + kind;
                UiKit.Place((RectTransform)b.transform, new Vector2(0, 0), new Vector2(0, 0), new Vector2(160 + kind * 96, 10), new Vector2(88, 36));
            }
            _submit = UiKit.Button(root, "이 그림으로 제출", 15, Palette.Accent, Palette.OnAccent, Submit);
            _submit.name = "SubmitDrawing";
            UiKit.Place((RectTransform)_submit.transform, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-8, 10), new Vector2(180, 36));
            _status = UiKit.Label(root, "", 13, Palette.SubText, TextAnchor.MiddleRight);
            UiKit.Place(_status.rectTransform, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-196, 10), new Vector2(380, 36));
            RefreshStatus();
        }

        private static int[] Preset(int kind)
        {
            var p = new int[DrawRules.Days + 1];
            for (int d = 1; d <= DrawRules.Days; d++)
            {
                float t = d / (float)DrawRules.Days;
                float v = kind == 0 ? t * 0.8f + Mathf.Sin(d * 1.3f) * 0.05f
                    : kind == 1 ? -Mathf.Sin(Mathf.PI * t) * 0.7f + t * 0.3f
                    : d <= 25 ? d / 25f * 0.6f : 0.6f - (d - 25) * 0.3f;
                p[d] = Mathf.Clamp(Mathf.RoundToInt(v * DrawRules.Scale), -DrawRules.Scale, DrawRules.Scale);
            }
            return p;
        }

        private void Submit()
        {
            if (_pad == null || !_pad.HasDrawing) return;
            var points = _pad.Filled();
            if (_c.SubmitDrawing(points) == CommandStatus.Sent) { _sent = points; UiSound.Play(UiSound.Kind.Coin); }
            RefreshStatus();
        }

        /// <summary>매 화면 갱신·매 프레임: 제출 현황, 마감 직전 자동 제출.</summary>
        public void Refresh(double remainingSeconds)
        {
            var s = _c.Store.Public;
            if (s == null || _pad == null) return;
            // 그려 놓고 제출을 안 눌렀으면 마감 1.5초 전에 지금 그림을 보낸다(안 그렸으면 서버가 대신 그림).
            if (!_autoSent && !s.paused && !s.developerMode && remainingSeconds > 0 && remainingSeconds < 1.5 && _pad.HasDrawing && !Same(_pad.Filled(), _sent))
            { _autoSent = true; Submit(); }
            RefreshStatus();
        }

        private static bool Same(int[] a, int[] b) => a != null && b != null && a.SequenceEqual(b);

        private void RefreshStatus()
        {
            var s = _c.Store.Public;
            if (_status == null || s == null) return;
            var done = s.draw?.submittedIds ?? new string[0];
            string others = string.Join("  ", (s.players ?? new Player[0]).Select(p => (done.Contains(p.playerId) ? "<color=#5CD17A>✔</color>" : "<color=#7A6748>…</color>") + p.playerId));
            bool mineSent = done.Contains(_c.LocalPlayerId) && _sent != null;
            bool changed = mineSent && _pad.HasDrawing && !Same(_pad.Filled(), _sent);
            string mine = !_pad.HasDrawing ? (mineSent ? "제출함" : "아직 안 그림 · 안 그리면 자동으로 그려집니다")
                : !mineSent ? "그렸으면 제출을 누르세요" : changed ? "<color=#E8892B>고친 그림은 다시 제출해야 반영</color>" : "<color=#5CD17A>제출 완료</color> · 고쳐서 다시 제출 가능";
            string text = mine + "\n" + others;
            if (_status.text != text) _status.text = text;
            bool can = _pad.HasDrawing && !s.paused && !_c.Store.HasPending(DrawRules.Submit) && (!mineSent || changed);
            UiKit.SetButton(_submit, mineSent && !changed ? "제출함" : "이 그림으로 제출", can, can ? Palette.Accent : Palette.Disabled, can ? Palette.OnAccent : Palette.DisabledText);
        }
    }

    public static class DrawFx
    {
        private static readonly Color Orange = new Color32(0xE8, 0x89, 0x2B, 0xFF);
        private static readonly Color Hidden = new Color32(0xE8, 0x89, 0x2B, 0x22);

        /// <summary>그리기·작은 그림 공통 배경: 0선, 5일 눈금, 26~30일(결말) 음영.</summary>
        public static void Grid(LineChartGraphic chart, bool big)
        {
            chart.Clear();
            chart.SetRange(0, DrawRules.Days, -DrawRules.Scale, DrawRules.Scale);
            chart.AddBand(DrawRules.VisibleDays, DrawRules.Days, Hidden);
            for (int d = 5; d < DrawRules.Days; d += 5) chart.AddVLine(d, Palette.Grid, 1f);
            if (big) { chart.AddHLine(DrawRules.Scale / 2, Palette.Grid, 1f); chart.AddHLine(-DrawRules.Scale / 2, Palette.Grid, 1f); }
            chart.AddHLine(0, Palette.SubText, big ? 2f : 1f);
            chart.AddVLine(DrawRules.VisibleDays, Orange, big ? 2f : 1f);
        }

        public static void AxisLabels(RectTransform frame, RectTransform area, bool big)
        {
            int size = big ? 12 : 10;
            var up = UiKit.Label(frame, big ? "상승 ▲" : "▲", size, Palette.Up, TextAnchor.UpperLeft); UiKit.Stretch(up.rectTransform, 4, 2, 4, 2);
            var down = UiKit.Label(frame, big ? "하락 ▼" : "▼", size, Palette.Down, TextAnchor.LowerLeft); UiKit.Stretch(down.rectTransform, 4, 2, 4, 2);
            var start = UiKit.Label(frame, "0일", size, Palette.SubText, TextAnchor.LowerLeft); UiKit.Stretch(start.rectTransform, big ? 12 : 6, 0, 0, 2);
            start.rectTransform.offsetMin = new Vector2(big ? 60 : 18, 2);
            var end = UiKit.Label(frame, (big ? "결말 · 나만 앎  " : "") + "30일", size, Orange, TextAnchor.LowerRight); UiKit.Stretch(end.rectTransform, 0, 0, 8, 2);
            if (big)
            {
                var mark = UiKit.Label(frame, DrawRules.VisibleDays + "일", size, Orange, TextAnchor.UpperCenter);
                UiKit.Place(mark.rectTransform, new Vector2(DrawRules.VisibleDays / (float)DrawRules.Days, 1), new Vector2(.5f, 1), new Vector2(0, -2), new Vector2(60, 16));
                var hint = UiKit.Label(area, "<color=#B39C74>여기를 마우스로 누른 채 왼쪽에서 오른쪽으로 끌어 그리세요</color>", 13, Palette.SubText, TextAnchor.UpperCenter);
                UiKit.Stretch(hint.rectTransform, 0, 4, 0, 0);
            }
        }

        private static RectTransform Overlay(RectTransform screen, string name, float autoClose)
        {
            var old = screen.Find(name);
            if (old != null) UnityEngine.Object.Destroy(old.gameObject);
            var dim = UiKit.Panel(screen, name, new Color(0, 0, 0, 0.9f), raycast: true);
            UiKit.Stretch(dim.rectTransform);
            dim.transform.SetAsLastSibling();
            var root = dim.rectTransform;
            UiKit.Click(dim.gameObject, () => { if (root != null) UnityEngine.Object.Destroy(root.gameObject); });
            if (Application.isPlaying && autoClose > 0) UnityEngine.Object.Destroy(root.gameObject, autoClose);
            return root;
        }

        private static Text Line(RectTransform parent, string text, int size, float y, float height, Color? color = null)
        {
            var box = UiKit.Rect(parent, "Line");
            UiKit.Place(box, new Vector2(.5f, .5f), new Vector2(.5f, .5f), new Vector2(0, y), new Vector2(1100, height));
            return UiKit.Label(box, text, size, color ?? Color.white, TextAnchor.MiddleCenter);
        }

        /// <summary>작은 그림 카드 하나. points가 25일까지면 26~30일은 '?'로.</summary>
        private static RectTransform Card(RectTransform parent, string title, int[] points, Color lineColor, bool highlight, Vector2 pos, Vector2 size, int[] actualBps = null, string company = null)
        {
            var panel = UiKit.Panel(parent, "DrawingCard", highlight ? Palette.Maroon : Palette.Card, rounded: true);
            UiKit.Place(panel.rectTransform, new Vector2(.5f, .5f), new Vector2(.5f, .5f), pos, size);
            UiKit.AddFrame(panel, highlight ? Palette.MaroonBorder : Palette.CardBorder);
            var head = UiKit.Label(panel.transform, title, 18, highlight ? Palette.MaroonText : Palette.Text, TextAnchor.UpperLeft);
            UiKit.Stretch(head.rectTransform, 10, 6, 10, 0);
            var area = UiKit.Rect(panel.transform, "Mini"); UiKit.Stretch(area, 10, 34, 10, 18);
            var chart = area.gameObject.AddComponent<LineChartGraphic>();
            Grid(chart, false);
            if (actualBps != null && company != null)
            {
                float range = DrawRules.RangeBps(company);
                chart.AddSeries(Enumerable.Range(0, Math.Min(actualBps.Length, DrawRules.Days + 1)).Select(d => new Vector2(d, actualBps[d] * DrawRules.Scale / range)).ToList(), new Color(1, 1, 1, 0.85f), 2f);
            }
            if (points != null && points.Length > 1)
                chart.AddSeries(Enumerable.Range(0, Math.Min(points.Length, DrawRules.Days + 1)).Select(d => new Vector2(d, points[d])).ToList(), lineColor, 3f);
            if (points != null && points.Length <= DrawRules.VisibleDays + 1)
            {
                var q = UiKit.Label(area, "?", 26, Orange, TextAnchor.MiddleCenter, FontStyle.Bold);
                q.rectTransform.anchorMin = new Vector2(DrawRules.VisibleDays / (float)DrawRules.Days, 0); q.rectTransform.anchorMax = Vector2.one;
                q.rectTransform.offsetMin = q.rectTransform.offsetMax = Vector2.zero;
            }
            AxisLabels(panel.rectTransform, area, false);
            return panel.rectTransform;
        }

        private static bool IsMine(DrawingCard card, int[] mine) => mine != null && card?.points != null && DrawRules.VisiblePart(mine).SequenceEqual(card.points);

        /// <summary>그림 4장 공개. 내 그림은 강조하고 30일 전체를 보여 준다.</summary>
        public static void Gallery(RectTransform screen, DrawTurnState draw, int[] mine, float autoClose = 0)
        {
            if (screen == null || draw?.cards == null || draw.cards.Length == 0) return;
            var root = Overlay(screen, "DrawGallery", autoClose);
            Line(root, "<color=#E8892B><b>그래프 그리기 턴</b></color>", 46, 255, 60);
            Line(root, "6개 기업 중 <b>1곳</b>이 아래 그림 중 <b>1장</b>대로 움직입니다 · 누가 그렸는지는 비밀", 22, 205, 34);
            Line(root, "<color=#B39C74>공개 날짜와 정보 구매로 어느 기업이 어떤 그림을 따라가는지 찾아보세요 · 26~30일 결말(?)은 그린 사람만 압니다</color>", 15, 172, 26);
            var cards = draw.cards;
            for (int i = 0; i < cards.Length; i++)
            {
                bool own = IsMine(cards[i], mine);
                var pos = new Vector2(-275 + (i % 2) * 550, 40 - (i / 2) * 190);
                if (cards.Length <= 2) pos.y = -40;
                var card = Card(root, "그림 " + cards[i].label + (own ? "  <size=13>· 내 그림 (결말까지 보임)</size>" : ""), own ? mine : cards[i].points,
                    own ? Orange : Palette.Accent, own, pos, new Vector2(530, 175));
                UiAnim.FlipIn(card, "draw-gallery:" + i + ":" + string.Join(",", cards[i].points), 0.05f + i * 0.1f, 0.3f);
            }
            Line(root, "<color=#9A9A9A>화면을 누르면 닫힘 · 위쪽 띠의 '그림 보기'로 다시 열 수 있습니다</color>", 15, -250, 26);
            UiSound.Play(UiSound.Kind.Turn);
        }

        /// <summary>정답 발표: 어느 기업이 누구의 그림이었는지 + 그림과 실제 주가 겹쳐 보기.</summary>
        public static void Reveal(RectTransform screen, DrawTurnState draw, RevealedCompany[] market, string me, Func<string, string> nameOf)
        {
            if (screen == null || draw == null || !draw.revealed || string.IsNullOrEmpty(draw.companyId)) return;
            var root = Overlay(screen, "DrawReveal", 9f);
            var company = CompanyCatalog.Get(draw.companyId);
            string companyName = company != null ? company.Label : draw.companyId;
            string author = draw.authorId == me ? "<color=#E8892B>나(" + me + ")</color>" : nameOf?.Invoke(draw.authorId) ?? draw.authorId;
            Line(root, "<color=#E8892B><b>정답 공개</b></color>", 46, 230, 60);
            var main = Line(root, "<b>" + companyName + "</b>의 이번 턴 주가는 <b>그림 " + draw.authorLabel + "</b>였습니다", 28, 170, 44);
            var who = Line(root, "그린 사람: <b>" + author + "</b>", 26, 125, 40);
            var actual = market?.FirstOrDefault(c => c.companyId == draw.companyId)?.dailyChangesBps;
            var card = Card(root, "주황 = 그림 · 흰색 = 실제 " + draw.companyId + " 주가", draw.authorDrawing, Orange, false, new Vector2(0, -60), new Vector2(760, 280), actual, draw.companyId);
            UiAnim.Rise(main.rectTransform.parent as RectTransform, 0.2f);
            UiAnim.Rise(who.rectTransform.parent as RectTransform, 0.9f);
            UiAnim.Rise(card, 1.3f);
            Line(root, "<color=#9A9A9A>화면을 누르면 닫힘</color>", 15, -230, 26);
            UiSound.Play(UiSound.Kind.Turn);
        }
    }
}
