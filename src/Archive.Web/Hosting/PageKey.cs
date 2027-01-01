using System.Security.Cryptography;
using System.Text;

namespace Archive.Web.Hosting;

/// <summary>
/// What an address calls a person or a conversation.
/// </summary>
/// <remarks>
/// An id is not fit for one. Formats without account ids are keyed by what they do have, which is a
/// phone number or a name, and an address ends up in the browser's history, in a proxy's log and in
/// anything it is pasted into (P6). A short hash finds the same row and says nothing.
/// </remarks>
public static class PageKey
{
    public static string Of(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..16];
    }

    public static string Conversation(string personId, long? messageId = null) =>
        $"/conversations/{Of(personId)}" + (messageId is { } id ? $"?message={id}" : string.Empty);
}
