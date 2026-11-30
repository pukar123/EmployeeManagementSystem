namespace Pukar.Shared;

/// <summary>
/// Thrown when a sign-in is refused because too many attempts have failed, either for this email from this
/// address or for the account as a whole. Hosts turn it into the shared 429 <c>rate_limited</c> answer with a
/// <c>Retry-After</c> header, which looks the same whether or not the account exists.
/// </summary>
public class TooManyAttemptsException : Exception
{
    public TooManyAttemptsException(TimeSpan retryAfter, string limitName)
        : base("Too many attempts. Please wait a moment and try again.")
    {
        RetryAfter = retryAfter;
        LimitName = limitName;
    }

    /// <summary>How long the caller should wait before trying again.</summary>
    public TimeSpan RetryAfter { get; }

    /// <summary>Which limit refused the attempt (for logs only; never shown to the caller).</summary>
    public string LimitName { get; }
}
