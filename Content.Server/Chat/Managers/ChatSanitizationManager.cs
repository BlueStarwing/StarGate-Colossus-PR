using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Content.Shared.CCVar;
using Robust.Shared.Configuration;

namespace Content.Server.Chat.Managers;

/// <summary>
///     Sanitizes messages!
///     It currently ony removes the shorthands for emotes (like "lol" or "^-^") from a chat message and returns the last
///     emote in their message
/// </summary>
public sealed partial class ChatSanitizationManager : IChatSanitizationManager
{
    private static readonly (Regex regex, string emoteKey, string shorthand)[] ShorthandToEmote = // SCM
    [
        // SCM-start
        Entry("хд", "chatsan-laughs"),
        Entry("о-о", "chatsan-wide-eyed"),
        Entry("о.о", "chatsan-wide-eyed"),
        Entry("0_о", "chatsan-wide-eyed"),
        Entry("о/", "chatsan-waves"),
        Entry("о7", "chatsan-salutes"),
        Entry("лмао", "chatsan-laughs"),
        Entry("рофл", "chatsan-laughs"),
        Entry("яхз", "chatsan-shrugs"),
        Entry(":О", "chatsan-surprised"),
        Entry("кек", "chatsan-laughs"),
        Entry("Т_Т", "chatsan-cries"),
        Entry("T_T", "chatsan-cries"),
        Entry("0_o", "chatsan-wide-eyed"),
        Entry("=_(", "chatsan-cries"),
        Entry("!с", "chatsan-laughs"),
        Entry("!в", "chatsan-sighs"),
        Entry("!х", "chatsan-claps"),
        Entry("!щ", "chatsan-snaps"),
        Entry("))", "chatsan-smiles-widely"),
        Entry(")", "chatsan-smiles"),
        Entry("((", "chatsan-sad-deeply"),
        Entry("(", "chatsan-sad"),
        Entry("??", "chatsan-questioning"),
        Entry("?", "chatsan-questioning"),
        // SCM-end
        Entry(":)", "chatsan-smiles"),
        Entry(":]", "chatsan-smiles"),
        Entry("=)", "chatsan-smiles"),
        Entry("=]", "chatsan-smiles"),
        Entry("(:", "chatsan-smiles"),
        Entry("[:", "chatsan-smiles"),
        Entry("(=", "chatsan-smiles"),
        Entry("[=", "chatsan-smiles"),
        Entry("^^", "chatsan-smiles"),
        Entry("^-^", "chatsan-smiles"),
        Entry(":(", "chatsan-frowns"),
        Entry(":[", "chatsan-frowns"),
        Entry("=(", "chatsan-frowns"),
        Entry("=[", "chatsan-frowns"),
        Entry("):", "chatsan-frowns"),
        Entry(")=", "chatsan-frowns"),
        Entry("]:", "chatsan-frowns"),
        Entry("]=", "chatsan-frowns"),
        Entry(":D", "chatsan-smiles-widely"),
        Entry("D:", "chatsan-frowns-deeply"),
        Entry(":O", "chatsan-surprised"),
        Entry(":3", "chatsan-smiles"),
        Entry(":S", "chatsan-uncertain"),
        Entry(":>", "chatsan-grins"),
        Entry(":<", "chatsan-pouts"),
        Entry("xD", "chatsan-laughs"),
        Entry(":'(", "chatsan-cries"),
        Entry(":'[", "chatsan-cries"),
        Entry("='(", "chatsan-cries"),
        Entry("='[", "chatsan-cries"),
        Entry(")':", "chatsan-cries"),
        Entry("]':", "chatsan-cries"),
        Entry(")'=", "chatsan-cries"),
        Entry("]'=", "chatsan-cries"),
        Entry(";-;", "chatsan-cries"),
        Entry(";_;", "chatsan-cries"),
        Entry("qwq", "chatsan-cries"),
        Entry(":u", "chatsan-smiles-smugly"),
        Entry(":v", "chatsan-smiles-smugly"),
        Entry(">:i", "chatsan-annoyed"),
        Entry(":i", "chatsan-sighs"),
        Entry(":|", "chatsan-sighs"),
        Entry(":p", "chatsan-stick-out-tongue"),
        Entry(";p", "chatsan-stick-out-tongue"),
        Entry(":b", "chatsan-stick-out-tongue"),
        Entry("0-0", "chatsan-wide-eyed"),
        Entry("o-o", "chatsan-wide-eyed"),
        Entry("o.o", "chatsan-wide-eyed"),
        Entry("._.", "chatsan-surprised"),
        Entry(".-.", "chatsan-confused"),
        Entry("-_-", "chatsan-unimpressed"),
        Entry("smh", "chatsan-unimpressed"),
        Entry("o/", "chatsan-waves"),
        Entry("^^/", "chatsan-waves"),
        Entry(":/", "chatsan-uncertain"),
        Entry(":\\", "chatsan-uncertain"),
        Entry("lmao", "chatsan-laughs"),
        Entry("lmfao", "chatsan-laughs"),
        Entry("lol", "chatsan-laughs"),
        Entry("lel", "chatsan-laughs"),
        Entry("kek", "chatsan-laughs"),
        Entry("rofl", "chatsan-laughs"),
        Entry("o7", "chatsan-salutes"),
        Entry(";_;7", "chatsan-tearfully-salutes"),
        Entry("idk", "chatsan-shrugs"),
        Entry(";)", "chatsan-winks"),
        Entry(";]", "chatsan-winks"),
        Entry("(;", "chatsan-winks"),
        Entry("[;", "chatsan-winks"),
        Entry(":')", "chatsan-tearfully-smiles"),
        Entry(":']", "chatsan-tearfully-smiles"),
        Entry("=')", "chatsan-tearfully-smiles"),
        Entry("=']", "chatsan-tearfully-smiles"),
        Entry("(':", "chatsan-tearfully-smiles"),
        Entry("[':", "chatsan-tearfully-smiles"),
        Entry("('=", "chatsan-tearfully-smiles"),
        Entry("['=", "chatsan-tearfully-smiles"),
    ];

    // SCM-start
    // Check the original text once. Only the ordered rules below may consume punctuation or whitespace.
    private static readonly Regex AnyShorthand = new(
        @"(?<!\S)(?:" + string.Join('|', Array.ConvertAll(ShorthandToEmote, entry => Regex.Escape(entry.shorthand))) +
        @")(?=\p{P}|\s|$)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // SCM-end

    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private ILocalizationManager _loc = default!;

    private bool _doSanitize;

    public void Initialize()
    {
        // SCM: Warm both the filter and the table before the first in-game message.
        _ = AnyShorthand.IsMatch(ShorthandToEmote[0].shorthand); // SCM
        _configurationManager.OnValueChanged(CCVars.ChatSanitizerEnabled, x => _doSanitize = x, true);
    }

    /// <summary>
    ///     Remove the shorthands from the message, returning the last one found as the emote
    /// </summary>
    /// <param name="message">The pre-sanitized message</param>
    /// <param name="speaker">The speaker</param>
    /// <param name="sanitized">The sanitized message with shorthands removed</param>
    /// <param name="emote">The localized emote</param>
    /// <returns>True if emote has been sanitized out</returns>
    public bool TrySanitizeEmoteShorthands(string message,
        EntityUid speaker,
        out string sanitized,
        [NotNullWhen(true)] out string? emote)
    {
        emote = null;
        sanitized = message;

        if (!_doSanitize)
            return false;

        // SCM-start
        if (!AnyShorthand.IsMatch(message))
        {
            sanitized = message.Trim();
            return false;
        }
        // SCM-end

        // -1 is just a canary for nothing found yet
        var lastEmoteIndex = -1;

        foreach (var (r, emoteKey, shorthand) in ShorthandToEmote) // SCM
        {
            // We're using sanitized as the original message until the end so that we can make sure the indices of
            // the emotes are accurate.
            // SCM-start
            // An ASCII symbol or digit must occur literally, even with culture-sensitive case folding.
            var first = shorthand[0];
            if (char.IsAscii(first) && !char.IsAsciiLetter(first) && !sanitized.Contains(first))
                continue;

            var matches = r.EnumerateMatches(sanitized);
            if (!matches.MoveNext())
                continue;

            var lastMatch = matches.Current;
            // SCM-end

            if (lastMatch.Index > lastEmoteIndex)
            {
                lastEmoteIndex = lastMatch.Index;
                emote = _loc.GetString(emoteKey, ("ent", speaker));
            }

            message = r.Replace(message, string.Empty);
        }

        sanitized = message.Trim();
        return emote is not null;
    }

    private static (Regex regex, string emoteKey, string shorthand) Entry(string shorthand, string emoteKey) // SCM
    {
        // We have to escape it because shorthands like ":)" or "-_-" would break the regex otherwise.
        var escaped = Regex.Escape(shorthand);

        // So there are 2 cases:
        // - If there is whitespace before it and after it is either punctuation, whitespace, or the end of the line
        //   Delete the word and the whitespace before
        // - If it is at the start of the string and is followed by punctuation, whitespace, or the end of the line
        //   Delete the word and the punctuation if it exists.
        var pattern = new Regex(
            $@"\s{escaped}(?=\p{{P}}|\s|$)|^{escaped}(?:\p{{P}}|(?=\s|$))",
            RegexOptions.RightToLeft | RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // SCM: A successful match also compiles the matcher's otherwise lazy success path.
        _ = pattern.Replace(shorthand, string.Empty); // SCM
        return (pattern, emoteKey, shorthand); // SCM
    }
}
