using System.Text;

namespace SaleTally.Core;

public enum CategoryKind
{
    Normal,
    /// <summary>Cars, motorcycles, boats: eBay has a separate fee system for these.</summary>
    Vehicle,
    /// <summary>Real estate: listing and notice fees instead of a percentage.</summary>
    RealEstate
}

/// <summary>An eBay category, as its full path ("Music > CDs").</summary>
public sealed record Category(string Path)
{
    public string Name { get; } = Path[(Path.LastIndexOf(" > ", StringComparison.Ordinal) is var i and >= 0 ? i + 3 : 0)..];
    public string Parent { get; } = Path.LastIndexOf(" > ", StringComparison.Ordinal) is var i and >= 0 ? Path[..i] : "";
    public override string ToString() => Path;
}

/// <summary>All categories: finds them from what someone types, and finds the fee row for each.</summary>
public sealed class CategoryCatalog
{
    private static readonly string[] MotorsWithNormalFees =
        ["partsaccessories", "automotivetoolssupplies", "safetysecurityaccessories"];

    /// <summary>Everyday words that eBay's category names do not use.</summary>
    private static readonly Dictionary<string, string> EverydayWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["purse"] = "womens bags handbags", ["purses"] = "womens bags handbags", ["handbag"] = "womens bags handbags",
        ["sneaker"] = "athletic shoes", ["sneakers"] = "athletic shoes", ["trainers"] = "athletic shoes",
        ["dvd"] = "dvds", ["bluray"] = "blu ray", ["vinyl"] = "vinyl records", ["lp"] = "vinyl records",
        ["pokemon"] = "collectible card games", ["laptop"] = "laptops", ["iphone"] = "cell phones smartphones",
        ["phone"] = "cell phones", ["ps5"] = "video game consoles", ["xbox"] = "video game consoles",
        ["nintendo"] = "video game consoles", ["novel"] = "fiction", ["couch"] = "sofas",
        ["dishes"] = "dinnerware", ["tshirt"] = "shirts"
    };

    private readonly (Category Category, string[] Words, int NameStart)[] _index;

    /// <param name="keywords">More words that should find a category, by its path.</param>
    public CategoryCatalog(IEnumerable<string> paths, IReadOnlyDictionary<string, string>? keywords = null)
    {
        Categories = [.. paths.Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase).Select(p => new Category(p.Trim()))];
        _index = [.. Categories.Select(c =>
        {
            var parent = Words(c.Parent);
            return (c, (string[])[.. parent, .. Words(c.Name), .. Words(keywords?.GetValueOrDefault(c.Path) ?? "")], parent.Length);
        })];
    }

    public IReadOnlyList<Category> Categories { get; }

    /// <summary>Categories where every typed word starts a word of the path, best matches first.</summary>
    public IReadOnlyList<Category> Search(string typed, int limit = 40)
    {
        var words = Words(typed);
        if (words.Length == 0)
            return [];
        var direct = Find(words, limit);
        var everyday = Words(string.Join(' ', words.Select(w => EverydayWords.GetValueOrDefault(w, w))));
        return everyday.SequenceEqual(words)
            ? direct
            : [.. Find(everyday, limit).Concat(direct).Distinct().Take(limit)];
    }

    private List<Category> Find(string[] typed, int limit) =>
        [.. _index.Select(e => (e.Category, Score: Score(e.Words, e.NameStart, typed)))
            .Where(e => e.Score > 0)
            .OrderByDescending(e => e.Score).ThenBy(e => e.Category.Path.Length)
            .Take(limit).Select(e => e.Category)];

    private static int Score(string[] words, int nameStart, string[] typed)
    {
        var score = 1;
        foreach (var word in typed)
        {
            var best = 0;
            for (var i = 0; i < words.Length; i++)
            {
                if (!words[i].StartsWith(word, StringComparison.Ordinal))
                    continue;
                // a hit in the category's own name beats one in its parents; whole words beat beginnings
                best = Math.Max(best, (i >= nameStart ? 10 : 2) + (words[i].Length == word.Length ? 5 : 0));
            }
            if (best == 0)
                return 0;
            score += best;
        }
        // plain, general categories first: long paths and wholesale lots are rarely what someone means
        return Math.Max(1, score * 10 - 3 * words.Length - (words.Contains("wholesale") ? 40 : 0));
    }

    public static CategoryKind KindOf(string path)
    {
        var segments = Segments(path);
        if (segments[0] == "realestate")
            return CategoryKind.RealEstate;
        return segments[0] == "ebaymotors" && segments.Length > 1 && !MotorsWithNormalFees.Contains(segments[1])
            ? CategoryKind.Vehicle
            : CategoryKind.Normal;
    }

    /// <summary>The fee row for a category: the most specific one wins, otherwise "Most categories".</summary>
    public static FeeRule RuleFor(FeeSchedule fees, string? path)
    {
        var usual = fees.Rules.Single(r => r.IsDefault);
        if (string.IsNullOrWhiteSpace(path))
            return usual;
        var segments = Segments(path);
        var best = (Rule: usual, Length: 0);
        foreach (var rule in fees.Rules)
        {
            var length = rule.Categories.Max(c => (int?)MatchLength(segments, c)) ?? 0;
            var excluded = rule.Exceptions.Max(c => (int?)MatchLength(segments, c)) ?? 0;
            if (length > best.Length && excluded <= length)
                best = (rule, length);
        }
        return best.Rule;
    }

    /// <summary>How many levels of the path a fee-table name covers; 0 when it is a different category.</summary>
    private static int MatchLength(string[] path, string feeName)
    {
        var name = Segments(feeName);
        if (path.Length >= name.Length && path.Take(name.Length).SequenceEqual(name))
            return name.Length;
        // eBay lists NFT categories by their own name only, without the parents
        return name.Length == 1 && name[0].EndsWith("nfts", StringComparison.Ordinal)
            ? Array.IndexOf(path, name[0]) + 1
            : 0;
    }

    /// <summary>Path levels with case and punctuation removed, so "Parts &amp; Accessories" always compares equal.</summary>
    private static string[] Segments(string path) =>
        [.. path.Split(" > ").Select(s => string.Concat(s.Where(char.IsLetterOrDigit)).ToLowerInvariant())];

    private static string[] Words(string text)
    {
        var clean = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
                clean.Append(c);
            else if (c is not ('\'' or '’'))
                clean.Append(' ');
        }
        return clean.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }
}
