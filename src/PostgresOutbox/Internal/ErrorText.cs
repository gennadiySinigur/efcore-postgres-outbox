using System.Text;

namespace PostgresOutbox.Internal;

internal static class ErrorText
{
    internal const int MaxLength = 4000;

    /// <summary>
    /// Makes an exception message safe to store. It is somebody else's text, and if Postgres
    /// rejected it, the failure could not be recorded and the same message would block the outbox
    /// on every pass.
    /// </summary>
    public static string From(Exception exception)
    {
        var text = $"{exception.GetType().Name}: {exception.Message}";

        if (text.Length > MaxLength)
        {
            text = text[..MaxLength];
        }

        // Postgres text cannot hold NUL. The round trip replaces unpaired surrogates, including one
        // the cut above may have left.
        return Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text.Replace('\0', ' ')));
    }
}
