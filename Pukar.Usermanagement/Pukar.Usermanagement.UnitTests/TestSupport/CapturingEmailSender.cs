using Pukar.Usermanagement.Application.Services.Email;

namespace Pukar.Usermanagement.UnitTests.TestSupport;

/// <summary>Keeps every email instead of sending it; optionally throws to act like an SMTP failure.</summary>
internal sealed class CapturingEmailSender : IEmailSender
{
    private readonly List<EmailMessage> _messages = [];

    /// <summary>When set, sending to this address throws.</summary>
    public string? FailFor { get; set; }

    public IReadOnlyList<EmailMessage> Messages
    {
        get
        {
            lock (_messages)
                return _messages.ToList();
        }
    }

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        if (FailFor is not null && string.Equals(message.ToEmail, FailFor, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"SMTP refused {message.ToEmail}");

        lock (_messages)
            _messages.Add(message);
        return Task.CompletedTask;
    }
}
