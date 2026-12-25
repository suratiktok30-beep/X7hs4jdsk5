// Database access through the Supabase function game_api (no database password on the player's PC). Sync API to fit the existing sync request handler.
using System.Text;
using System.Text.Json;

public record ItemRow(long Id, long? ClubId, long AssetId, long DefinitionId, int Rating, int RareFlag, string Position, string Pile, int Contract, int Fitness, int Owners, bool Untradeable);
public record NewItem(long AssetId, long DefinitionId, int Rating, int RareFlag, string Position);
public record PackRow(int PackId, string Name, string Description, long CoinPrice, int PointPrice, int CardCount, int MinRating, int MaxRating, int GuaranteedRare, string WeightConfig);
public record AuctionRow(long TradeId, ItemRow Item, long? SellerClubId, long StartingBid, long BuyNow, long CurrentBid, long? HighBidder, long SecondsLeft, string Status);
public enum BidResult { Ok, BoughtNow, NotFound, Closed, OwnAuction, NoCoins, TooLow }

public static class Pg
{
    public const long StartingCoins = 200000;
    const string Url = "https://zntfihdnyiftermwdxdk.supabase.co/rest/v1/rpc/game_api";
    const string Key = "sb_publishable_KMcwBUJIv-1GU2w4hXfDfA_eAu34DrW";   // public key, safe to ship
    static readonly HttpClient H = new() { Timeout = TimeSpan.FromSeconds(15) };

    public static void Init() => Console.WriteLine("[DB] using Supabase game_api");

    static JsonElement Call(string action, object? args = null)
    {
        var token = JsonDocument.Parse(File.ReadAllText(DiscordAuth.FilePath)).RootElement.GetProperty("accessToken").GetString();
        using var req = new HttpRequestMessage(HttpMethod.Post, Url);
        req.Headers.Add("apikey", Key);
        if (Key.StartsWith("eyJ")) req.Headers.Add("Authorization", "Bearer " + Key);
        req.Content = new StringContent(JsonSerializer.Serialize(new { p_token = token, p_action = action, p = args ?? new { } }), Encoding.UTF8, "application/json");
        using var res = H.Send(req);
        var text = new StreamReader(res.Content.ReadAsStream()).ReadToEnd();
        if (!res.IsSuccessStatusCode) throw new Exception($"[DB] {action} failed ({(int)res.StatusCode}): {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    static long N(JsonElement e, string k) => e.GetProperty(k).ValueKind == JsonValueKind.Null ? 0 : e.GetProperty(k).GetInt64();
    static long? Opt(JsonElement e, string k) => e.GetProperty(k).ValueKind == JsonValueKind.Null ? null : e.GetProperty(k).GetInt64();
    static string S(JsonElement e, string k, string d = "") => e.GetProperty(k).GetString() ?? d;
    static ItemRow Item(JsonElement e) => new(N(e, "id"), Opt(e, "club_id"), N(e, "asset_id"), N(e, "definition_id"), (int)N(e, "rating"), (int)N(e, "rareflag"),
        S(e, "position", "CM"), S(e, "pile"), (int)N(e, "contract"), (int)N(e, "fitness"), (int)N(e, "owners"), e.GetProperty("untradeable").GetBoolean());
    static AuctionRow Auc(JsonElement e) => new(N(e, "trade_id"), Item(e.GetProperty("item")), Opt(e, "seller"), N(e, "start"), N(e, "bn"), N(e, "bid"), Opt(e, "high"), N(e, "secs"), S(e, "status"));
    static List<AuctionRow> Aucs(string action, object? args = null) => Call(action, args).EnumerateArray().Select(Auc).ToList();

    // the club is decided by the Discord login on the database side, so clubId arguments are not sent
    public static long EnsureClub(string username, string persona, string clubName) => Call("ensure_club", new { persona, club = clubName }).GetInt64();
    public static long Coins(long clubId) => Call("coins").GetInt64();
    public static long? AddCoins(long clubId, long delta) => Opt(Call("add_coins", new { delta }), "coins");
    public static void SetCoins(long clubId, long v) => Console.WriteLine("[DB] setting coins is admin-only now (use the panel)");
    public static List<PackRow> ActivePacks() => Call("packs").EnumerateArray().Select(e => new PackRow((int)N(e, "pack_id"), S(e, "name"), S(e, "description"),
        N(e, "coin_price"), (int)N(e, "point_price"), (int)N(e, "card_count"), (int)N(e, "min_rating"), (int)N(e, "max_rating"), (int)N(e, "guaranteed_rare_count"), e.GetProperty("weight_config").GetRawText())).ToList();
    public static void SeedPacks(IEnumerable<PackRow> ps) { }   // players must not write the pack catalog
    public static ItemRow? GetItem(long id) { var r = Call("item", new { item = id }).GetProperty("row"); return r.ValueKind == JsonValueKind.Null ? null : Item(r); }
    public static List<ItemRow> Inbox(long clubId) => Call("inbox").EnumerateArray().Select(Item).ToList();
    public static void SetPileAny(long itemId, string pile) => Call("claim", new { item = itemId });   // only ever used to move a card to the club
    public static long InsertItem(long clubId, long asset, long def, int rating, int rare, string pos, string pile) => Call("insert_item", new { asset, def, rating, rare, pos }).GetInt64();
    public static bool Touch(long clubId) => Call("touch").GetBoolean();
    public static List<(string name, string bio, int cards, int rare, string mode, int qty)> TakeGifts(long clubId) => Call("gifts").EnumerateArray()
        .Select(e => (S(e, "name"), S(e, "bio"), (int)N(e, "cards"), (int)N(e, "rare"), S(e, "mode"), (int)N(e, "qty"))).ToList();

    // ---------- transfer market ----------
    public static int Settle() => Call("settle").GetInt32();
    public static long? ListItem(long clubId, long itemId, long startBid, long buyNow, int durationSec) => Opt(Call("list", new { item = itemId, start = startBid, bn = buyNow, secs = durationSec }), "id");
    public static List<AuctionRow> Search(IDictionary<string, string> q) => Aucs("search", q);
    public static (BidResult res, long coins, long tradeId) Bid(long buyer, long tradeId, long bid)
    {
        var r = Call("bid", new { trade = tradeId, bid });
        return (Enum.Parse<BidResult>(S(r, "res")), N(r, "coins"), tradeId);
    }
    public static List<AuctionRow> TradePile(long clubId) => Aucs("tradepile");
    public static List<AuctionRow> Watchlist(long clubId) => Aucs("watchlist");
}
