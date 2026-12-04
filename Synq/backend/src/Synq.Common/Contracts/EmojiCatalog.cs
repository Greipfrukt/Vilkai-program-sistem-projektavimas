namespace Synq.Common.Contracts;

/// <summary>
/// Palaikomų reakcijų shortcode'ai (R-07, FR-018) – vienas sąrašas visiems: backend tikrina, web ir iOS rodo tą patį.
/// Nežinomas shortcode → 422 UNKNOWN_EMOJI.
/// </summary>
public static class EmojiCatalog
{
    public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>
    {
        ["thumbs_up"] = "👍",
        ["thumbs_down"] = "👎",
        ["heart"] = "❤️",
        ["joy"] = "😂",
        ["smile"] = "😄",
        ["wink"] = "😉",
        ["thinking"] = "🤔",
        ["open_mouth"] = "😮",
        ["cry"] = "😢",
        ["angry"] = "😠",
        ["clap"] = "👏",
        ["pray"] = "🙏",
        ["fire"] = "🔥",
        ["tada"] = "🎉",
        ["rocket"] = "🚀",
        ["eyes"] = "👀",
        ["white_check_mark"] = "✅",
        ["x"] = "❌",
        ["100"] = "💯",
        ["ok_hand"] = "👌",
    };

    public static bool IsSupported(string? shortcode) => shortcode is not null && All.ContainsKey(shortcode);
}
