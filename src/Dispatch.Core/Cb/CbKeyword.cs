using System.Text.RegularExpressions;

namespace Dispatch.Core.Cb;

/// <summary>Decides whether a push-to-talk sentence is for the CB: only when its first real word is "radio" or "breaker".</summary>
public static class CbKeyword
{
    static readonly Regex Word = new(@"[A-Za-z0-9']+(?:-[A-Za-z0-9']+)*", RegexOptions.Compiled);
    static readonly HashSet<string> Fillers = new(StringComparer.OrdinalIgnoreCase) { "uh", "um", "er", "ok", "okay" };
    static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase) { "radio", "breaker" };
    static readonly HashSet<string> Channel = new(StringComparer.OrdinalIgnoreCase) { "one-nine", "19", "1-9" };

    /// <summary>True when <paramref name="heard"/> starts with the keyword (after fillers); <paramref name="rest"/> is what follows,
    /// with repeated keywords and a channel call ("one-nine") removed and leading punctuation trimmed. "" when not for the CB.</summary>
    public static bool TrySplit(string heard, out string rest)
    {
        rest = "";
        if (string.IsNullOrWhiteSpace(heard)) return false;
        var words = Word.Matches(heard);
        int i = 0;
        while (i < words.Count && Fillers.Contains(words[i].Value)) i++;
        if (i >= words.Count || !Keywords.Contains(words[i].Value)) return false;
        while (i < words.Count && Keywords.Contains(words[i].Value)) i++;
        if (i < words.Count && Channel.Contains(words[i].Value)) i++;
        else if (i + 1 < words.Count && words[i].Value.Equals("one", StringComparison.OrdinalIgnoreCase)
                 && words[i + 1].Value.Equals("nine", StringComparison.OrdinalIgnoreCase)) i += 2;
        int end = i == 0 ? 0 : words[i - 1].Index + words[i - 1].Length;
        rest = heard[end..].TrimStart(' ', '\t', ',', '.', ':', ';', '!', '?', '-', '…').Trim();
        return true;
    }
}
