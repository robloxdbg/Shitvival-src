using System.Text;
using Google.Protobuf;

namespace Rbx.Api.Site;

/// <summary>
/// The home page's SDUI feed (<c>POST /discovery-api/v2/home-page</c>, protobuf). Roblox's own captured response is the base, so the
/// templates, literals and component layout are the real ones; only the component list is trimmed to what this site can feed and the
/// Continue carousel's game ids are replaced with the viewer's own.
/// </summary>
public static class HomeFeed
{
    sealed record F(int Field, int Wire, byte[] Data, ulong Val);

    static readonly Lazy<byte[]> Raw = new(() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Site", "home-page.bin")));
    static readonly HashSet<string> Keep = ["friends_carousel", "recommended_for_you_grid-0"];

    static List<F> Parse(byte[] b)
    {
        var o = new List<F>(); var s = new CodedInputStream(b); uint tag;
        while ((tag = s.ReadTag()) != 0)
        {
            var field = (int)(tag >> 3); var wire = (int)(tag & 7);
            switch (wire)
            {
                case 0: o.Add(new F(field, 0, [], s.ReadUInt64())); break;
                case 2: o.Add(new F(field, 2, s.ReadBytes().ToByteArray(), 0)); break;
                case 1: o.Add(new F(field, 1, BitConverter.GetBytes(s.ReadFixed64()), 0)); break;
                case 5: o.Add(new F(field, 5, BitConverter.GetBytes(s.ReadFixed32()), 0)); break;
                default: throw new InvalidOperationException("unsupported wire type");
            }
        }
        return o;
    }

    static byte[] Write(IEnumerable<F> fields)
    {
        using var ms = new MemoryStream(); var o = new CodedOutputStream(ms);
        foreach (var f in fields)
        {
            o.WriteTag(f.Field, (WireFormat.WireType)f.Wire);
            switch (f.Wire)
            {
                case 0: o.WriteUInt64(f.Val); break;
                case 2: o.WriteBytes(ByteString.CopyFrom(f.Data)); break;
                case 1: o.WriteFixed64(BitConverter.ToUInt64(f.Data)); break;
                case 5: o.WriteFixed32(BitConverter.ToUInt32(f.Data)); break;
            }
        }
        o.Flush(); return ms.ToArray();
    }

    static F Bytes(int field, byte[] data) => new(field, 2, data, 0);
    // the id is the first field; the rest of a component we do not keep may use wire types Parse does not model
    static string IdOf(F comp)
    {
        var s = new CodedInputStream(comp.Data); var tag = s.ReadTag();
        return tag >> 3 == 1 ? s.ReadString() : "";
    }

    public sealed record Game(long Id, long PlaceId, string Name, int Players, long Up, long Down);

    static F Str(int field, string v) => Bytes(field, Encoding.UTF8.GetBytes(v));
    static F Var(int field, long v) => new(field, 0, [], (ulong)v);

    /// <summary>
    /// The feed for a viewer: <paramref name="games"/> fill the Recommended grid (and carry the data every tile reads), and
    /// <paramref name="continueIds"/> are their recently played universe ids (empty drops the carousel).
    /// </summary>
    public static byte[] Build(IReadOnlyList<Game> games, IReadOnlyCollection<long> recommended, IReadOnlyList<long> continueIds, int friendCount)
    {
        var top = Parse(Raw.Value);
        var wrapper = Parse(top.First(f => f.Field == 1).Data);
        var feed = Parse(wrapper.First(f => f.Field == 2).Data);
        var f41 = Parse(feed.First(f => f.Field == 41).Data);

        var keep = new HashSet<string>(Keep);
        if (continueIds.Count > 0) keep.Add("continue_carousel");
        var rebuilt = new List<F>();
        foreach (var f in f41)
        {
            if (f.Field == 1)
            {
                var id = IdOf(f);
                if (id == "continue_carousel" && continueIds.Count > 0) rebuilt.Add(Bytes(1, WithContinue(f, continueIds).Data));
                else if (id == "friends_carousel") rebuilt.Add(Bytes(1, WithFriendCount(f, friendCount).Data));
                else if (Keep.Contains(id)) rebuilt.Add(f);
            }
            else if (f.Field == 2) { if (keep.Contains(Encoding.UTF8.GetString(f.Data))) rebuilt.Add(f); }
            else if (f.Field == 4) rebuilt.Add(Bytes(4, Collection(f, games.Where(g => recommended.Contains(g.Id)).ToList())));
        }
        Replace(feed, 41, Write(rebuilt));
        Replace(wrapper, 2, Write(feed));
        Replace(top, 1, Write(wrapper));

        // the per-game data every tile reads (replaces the captured account's games)
        var at = top.FindIndex(f => f.Field == 2);
        top.RemoveAll(f => f.Field == 2);
        top.Insert(at, Bytes(2, Write(games.Select(g => Bytes(2, Write([Str(1, g.Id.ToString()), Bytes(2, Write([
            Var(1, g.Id), Str(2, g.Name), Var(4, g.PlaceId), Var(7, g.Players), Var(8, g.Up), Var(9, g.Down), Str(22, "Maturity: Minimal"), Var(27, 0)]))]))))));
        return Write(top);
    }

    /// <summary>The Recommended collection: one tile per game, tagged with the Recommended topic.</summary>
    static byte[] Collection(F captured, IReadOnlyList<Game> games)
    {
        var parts = Parse(captured.Data); // 1: name, 2: tiles
        var tiles = games.Select(g => Bytes(1, Write([Bytes(2, Write([Str(1, g.Id.ToString()), Str(25, "100000000"), Str(28, Guid.NewGuid().ToString())]))])));
        return Write([parts.First(p => p.Field == 1), Bytes(2, Write(tiles))]);
    }

    static void Replace(List<F> fields, int field, byte[] data)
    {
        var i = fields.FindIndex(f => f.Field == field);
        fields[i] = Bytes(field, data);
    }

    /// <summary>The captured friends row carries the captured account's friend count (48); this viewer's own replaces it.</summary>
    static F WithFriendCount(F comp, int count)
    {
        var parts = Parse(comp.Data);                              // 1: id, 2: body
        var body = Parse(parts.First(p => p.Field == 2).Data);     // 1: layout, 2: template name
        var layout = Parse(body.First(b => b.Field == 1).Data);    // 27: friends row
        var row = Parse(layout.First(l => l.Field == 27).Data);    // 5: count
        var i = row.FindIndex(r => r.Field == 5);
        if (i >= 0) row[i] = Var(5, count); else row.Add(Var(5, count));
        Replace(layout, 27, Write(row));
        Replace(body, 1, Write(layout));
        Replace(parts, 2, Write(body));
        return Bytes(1, Write(parts));
    }

    static F WithContinue(F comp, IReadOnlyList<long> ids)
    {
        var parts = Parse(comp.Data);                         // 1: id, 2: body
        var body = Parse(parts.First(p => p.Field == 2).Data);// 1: layout
        var layout = Parse(body.First(b => b.Field == 1).Data);// 11: sort
        var sort = Parse(layout.First(l => l.Field == 11).Data);
        var rebuilt = new List<F>();
        foreach (var f in sort)
        {
            if (f.Field == 2) continue;
            rebuilt.Add(f);
            if (f.Field == 1) rebuilt.AddRange(ids.Take(40).Select(id => Bytes(2, Write([Bytes(1, Encoding.UTF8.GetBytes(id.ToString()))]))));
        }
        Replace(layout, 11, Write(rebuilt));
        Replace(body, 1, Write(layout));
        Replace(parts, 2, Write(body));
        return Bytes(1, Write(parts));
    }
}
