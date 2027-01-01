using System.Globalization;

namespace Archive.Presentation;

/// <summary>What stands in for a face: initials, and a colour that is always the same one.</summary>
/// <remarks>Shared, so somebody is the same colour in the browser as they are in the window.</remarks>
public static class AvatarLook
{
    /// <summary>How many avatar colours the palette defines.</summary>
    public const int Palette = 7;

    /// <summary>
    /// One or two letters from a name.
    /// </summary>
    /// <remarks>
    /// Works on the first character of each of the first two words, whatever script they are in —
    /// Cyrillic names are as common in this archive as Latin ones, and anything that assumed
    /// ASCII would render half the contact list blank.
    /// </remarks>
    public static string InitialsOf(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "?";
        }

        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var letters = new List<string>(2);

        foreach (var word in words)
        {
            // The first *text element*, not the first char: an emoji or a combining pair is one
            // visible character made of several.
            var enumerator = StringInfo.GetTextElementEnumerator(word);

            if (enumerator.MoveNext() && enumerator.GetTextElement() is { Length: > 0 } element)
            {
                letters.Add(element.ToUpperInvariant());
            }

            if (letters.Count == 2)
            {
                break;
            }
        }

        return letters.Count > 0 ? string.Concat(letters) : "?";
    }

    /// <summary>
    /// A palette slot for a name, stable across runs.
    /// </summary>
    /// <remarks>
    /// <see cref="string.GetHashCode()"/> is randomized per process, so using it would give
    /// someone a different colour every launch. This is a plain sum, which is a poor hash and
    /// exactly the right one: it only has to spread names across seven buckets, and it has to do
    /// it the same way tomorrow.
    /// </remarks>
    public static int ColourOf(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return 0;
        }

        var total = 0;

        foreach (var c in name)
        {
            total = (total + c) % Palette;
        }

        return total;
    }
}
