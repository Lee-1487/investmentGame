using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BlackWhale.Flow;
using BlackWhale.Rules;
using BlackWhale.Rules.Information;
using BlackWhale.Shared;
using BlackWhale.UI.State;

namespace BlackWhale.Tests
{
    /// <summary>증강 "저격!" 검증: 전 종목(BANK 제외) 강제 매도, 5일 매수 금지, 턴당 1회, 대상 제한, 공개 기록, 방 명령.</summary>
    public static class SnipeValidation
    {
        private static void Check(bool ok, string message) => RoomValidation.Check(ok, "SNIPE: " + message);
        private static readonly string[] Players = { "P1", "P2", "P3", "P4" };

        public static string[] Run()
        {
            var names = new List<string>();
            Action<string, Action> run = (name, test) => { test(); names.Add("SNIPE/" + name); };
            run("catalog-attack-augment", Catalog);
            run("forces-every-stock-sold-keeps-bank", ForcedSale);
            run("blocks-buys-for-five-days", BuyBlock);
            run("once-per-turn-needs-augment-valid-target", Limits);
            run("room-command-public-record", RoomCommand);
            return names.ToArray();
        }

        private static List<string> OwnedAugments(MarketService market, string id)
        {
            var dictionary = (IDictionary)typeof(MarketService).GetField("stockPlayers", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(market);
            var player = dictionary[id]; return (List<string>)player.GetType().GetField("Augments").GetValue(player);
        }
        private static MarketService Live(int seed)
        {
            var m = MarketService.CreateStockSystem(seed);
            m.BeginTurn(new RequestContext("S", 1, Protocol.Info), Players);
            m.BeginLiveTrading();
            OwnedAugments(m, "P1").Add(SnipeRules.Id);
            return m;
        }
        private static RequestContext Ctx(string player, int turn = 1) => new RequestContext("S", turn, Protocol.Investment, player);
        private static ShareOrder Order(string company, int shares) => new ShareOrder { companyId = company, targetShares = shares };
        private static int Shares(MarketService m, string player, string company) => m.GetPortfolio(player).holdings.Single(h => h.companyId == company).shares;

        private static void Catalog()
        {
            Check(StockRules.Augments.Contains(SnipeRules.Id), "in the augment pool");
            Check(StockRules.Name(SnipeRules.Id) == "저격!" && StockRules.Category(SnipeRules.Id) == StockRules.AttackCategory, "name and attack category");
            Check(StockRules.Description(SnipeRules.Id).Contains("5일") && StockRules.Description(SnipeRules.Id).Contains("턴당 1회"), "description says five days and once per turn");
        }

        private static void ForcedSale()
        {
            var m = Live(61);
            Check(m.SetPosition(Ctx("P2"), Order("AI", 6)).Success && m.SetPosition(Ctx("P2"), Order("FOOD", 4)).Success
                  && m.SetPosition(Ctx("P2"), Order("BANK", 5)).Success, "P2 buys AI, FOOD and BANK");
            for (int d = 0; d < 3; d++) m.SimulateDay();
            Check(m.UseSnipe(Ctx("P1"), "P2").Success, "P1 snipes P2 on day 3");
            Check(Shares(m, "P2", "AI") == 0 && Shares(m, "P2", "FOOD") == 0, "every stock is sold");
            Check(Shares(m, "P2", "BANK") == 5, "BANK deposit is kept");
            var market = m.GetShareMarket();
            Check(market.Single(c => c.companyId == "AI").fills.Any(f => f.playerId == "P2" && f.day == 3 && f.quantity == -6)
                  && market.Single(c => c.companyId == "FOOD").fills.Any(f => f.playerId == "P2" && f.day == 3 && f.quantity == -4), "forced sales are public fills on the snipe day");
            var e = m.SnipesThisTurn.Single();
            Check(e.shooterId == "P1" && e.targetId == "P2" && e.day == 3 && e.closedShares == 10 && e.blockedUntilDay == 3 + SnipeRules.BlockDays, "public record");
            m.LockPortfolios(); m.SettleTurn(new RequestContext("S", 1, Protocol.Reveal));
            Check(m.GetSettlementDetail(1).Any(p => p.playerId == "P2"), "turn still settles");
        }

        private static void BuyBlock()
        {
            var m = Live(62);
            m.SetPosition(Ctx("P2"), Order("AI", 5));
            m.SimulateDay();
            Check(m.UseSnipe(Ctx("P1"), "P2").Success, "snipe on day 1");
            Check(m.GetPortfolio("P2").buyBlockedUntilDay == 1 + SnipeRules.BlockDays, "P2's own portfolio shows the block");
            Check(m.GetPortfolio("P3").buyBlockedUntilDay == 0, "others are not blocked");
            Check(m.SetPosition(Ctx("P2"), Order("AI", 1)).ErrorCode == "SNIPE_BLOCKED", "cannot buy right after");
            Check(m.SetPosition(Ctx("P2"), Order("BANK", 3)).Success, "BANK is still allowed");
            Check(m.SetPosition(Ctx("P2"), Order("BANK", 0)).Success, "selling is allowed");
            for (int d = 2; d <= 5; d++) { m.SimulateDay(); Check(m.SetPosition(Ctx("P2"), Order("BIO", 1)).ErrorCode == "SNIPE_BLOCKED", "still blocked on day " + d); }
            m.SimulateDay(); // day 6 = 1 + 5
            Check(m.GetPortfolio("P2").buyBlockedUntilDay == 0 && m.SetPosition(Ctx("P2"), Order("BIO", 1)).Success, "buying works again after five days");
            var s = new PublicState { stockSystem = true, phase = Protocol.Investment, turn = 1, snipes = m.SnipesThisTurn };
            Check(SnipeRules.BlockedDaysLeft(s, "P2", 3) == 3 && SnipeRules.BlockedDaysLeft(s, "P2", 6) == 0 && SnipeRules.BlockedDaysLeft(s, "P3", 3) == 0, "client counts days left");
            // 다음 턴에는 금지가 남지 않는다.
            m.LockPortfolios(); m.SettleTurn(new RequestContext("S", 1, Protocol.Reveal));
            var n = Live(63);
            n.SimulateDay(); n.UseSnipe(Ctx("P1"), "P2");
            n.LockPortfolios(); n.SettleTurn(new RequestContext("S", 1, Protocol.Reveal));
            n.BeginTurn(new RequestContext("S", 2, Protocol.Info), Players); n.BeginLiveTrading();
            Check(n.SetPosition(Ctx("P2", 2), Order("AI", 1)).Success, "block does not carry into the next turn");
        }

        private static void Limits()
        {
            var m = Live(64);
            Check(m.UseSnipe(Ctx("P2"), "P1").ErrorCode == "SNIPE_UNAVAILABLE", "needs the augment");
            Check(m.UseSnipe(Ctx("P1"), "P1").ErrorCode == "SNIPE_INVALID_TARGET", "cannot snipe yourself");
            Check(m.UseSnipe(Ctx("P1"), "NOPE").ErrorCode == "SNIPE_INVALID_TARGET", "unknown player");
            Check(m.UseSnipe(Ctx("P1"), "P3").Success, "first snipe");
            Check(m.UseSnipe(Ctx("P1"), "P4").ErrorCode == "SNIPE_USED", "only once per turn");
            var s1 = new PublicState { turn = 1, stockSystem = true, phase = Protocol.Investment };
            Check(!SnipeRules.CanUse(s1, m.GetPortfolio("P1")), "client hides it after use");
            m.LockPortfolios(); m.SettleTurn(new RequestContext("S", 1, Protocol.Reveal));
            m.BeginTurn(new RequestContext("S", 2, Protocol.Info), Players); m.BeginLiveTrading();
            Check(m.UseSnipe(Ctx("P1", 2), "P4").Success, "usable again next turn");
            var s2 = new PublicState { turn = 2, stockSystem = true, phase = Protocol.Investment };
            var fresh = new PortfolioState { augments = new[] { SnipeRules.Id } };
            Check(SnipeRules.CanTarget(s2, fresh, "P1", "P2") && !SnipeRules.CanTarget(s2, fresh, "P1", "P1"), "client: others yes, self no");
            s2.swapTurn = true; Check(!SnipeRules.CanUse(s2, fresh), "client hides it in the swap turn");
        }

        private sealed class Game
        {
            public TestClock Clock = new TestClock();
            public MarketService Market;
            public GameRoom Room;
            private int seq;
            public Game(int seed)
            {
                Market = MarketService.CreateStockSystem(seed);
                Room = new GameRoom("SNP" + seed, Market, new SharedInformationService(Market), Clock, fixedOrderForFixture: true,
                    settings: new GameSettings(5, 6, 2, enableProgressionFeatures: false));
                for (int i = 1; i <= 4; i++) Room.Join("c" + i, "Player " + i);
                for (int i = 1; i <= 4; i++) Send(i, "SET_READY", new CommandPayload { ready = true });
                Check(Send(1, "START_GAME", null).success, "start");
            }
            public CommandResult Send(int p, string type, CommandPayload payload)
                => Room.ProcessCommand("c" + p, new Command { type = type, turn = Room.Snapshot().turn, requestId = "s" + (++seq),
                    developerRevision = Room.Snapshot().developerRevision, payload = payload });
            public void Deadline() { var s = Room.Snapshot(); Clock.Seconds = s.phaseEndsAtServerSeconds; Room.Tick(); }
            public void Until(string phase) { for (int g = 0; g < 50 && Room.Snapshot().phase != phase; g++) Deadline(); }
        }

        private static void RoomCommand()
        {
            var g = new Game(7742);
            g.Until(Protocol.Investment);
            Check(g.Room.Snapshot().phase == Protocol.Investment, "trading starts");
            OwnedAugments(g.Market, "P1").Add(SnipeRules.Id);
            OwnedAugments(g.Market, "P2").Clear(); // 자동 선택된 증강(예: 매도 전용)이 매수를 막지 않게
            Check(g.Send(2, StockRules.Position, new CommandPayload { shareOrders = new[] { Order("AI", 3) } }).success, "P2 buys");
            Check(g.Send(1, SnipeRules.Use, new CommandPayload { targetPlayerId = "P2" }).success, "P1 snipes P2 by command");
            var s = g.Room.Snapshot();
            Check(s.snipes != null && s.snipes.Length == 1 && s.snipes[0].shooterId == "P1" && s.snipes[0].targetId == "P2" && s.snipes[0].closedShares == 3, "everyone sees who sniped whom");
            Check(g.Send(1, SnipeRules.Use, new CommandPayload { targetPlayerId = "P3" }).errorCode == "SNIPE_USED", "second snipe refused");
            Check(g.Send(2, StockRules.Position, new CommandPayload { shareOrders = new[] { Order("AI", 1) } }).errorCode == "SNIPE_BLOCKED", "P2 cannot buy back");
            var copy = DtoCopy.Copy(s);
            Check(copy.snipes != null && copy.snipes.Length == 1 && copy.snipes[0].targetId == "P2" && copy.snipes[0].blockedUntilDay == s.snipes[0].blockedUntilDay, "client copy keeps the record");
            var views = g.Room.DrainMessages().Where(d => d.Message.type == "PLAYER_VIEW").GroupBy(d => d.PlayerId).ToDictionary(x => x.Key, x => x.Last().Message.playerView);
            Check(views["P2"].portfolio.buyBlockedUntilDay > 0 && views["P1"].portfolio.snipeUsedTurn == s.turn, "views carry the block and the used turn");
            Check(DtoCopy.Copy(views["P2"].portfolio).buyBlockedUntilDay == views["P2"].portfolio.buyBlockedUntilDay, "portfolio copy keeps the block");
            while (g.Room.Snapshot().phase != Protocol.Ended) g.Deadline();
            Check(g.Market.GetScoreboard(6)?.gameComplete == true, "game finishes");
        }
    }
}
