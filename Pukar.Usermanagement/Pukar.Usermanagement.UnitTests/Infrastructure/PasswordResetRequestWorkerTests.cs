using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Pukar.Usermanagement.Application.Options;
using Pukar.Usermanagement.Application.Services.Auth;
using Pukar.Usermanagement.Infrastructure.Services;

namespace Pukar.Usermanagement.UnitTests.Infrastructure;

/// <summary>B13 U13: the forgot-password worker keeps going after a failure.</summary>
[TestFixture]
public sealed class PasswordResetRequestWorkerTests
{
    [Test]
    public async Task B13_U13_AFailingItemIsLogged_AndTheNextItemIsStillProcessed()
    {
        var processed = new List<string>();
        var auth = new Mock<IAuthService>();
        auth.Setup(a => a.ProcessPasswordResetRequestAsync("FAILS@EXAMPLE.COM", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SMTP down"));
        auth.Setup(a => a.ProcessPasswordResetRequestAsync("WORKS@EXAMPLE.COM", It.IsAny<CancellationToken>()))
            .Callback<string, CancellationToken>((email, _) => { lock (processed) processed.Add(email); })
            .Returns(Task.CompletedTask);

        var services = new ServiceCollection();
        services.AddScoped(_ => auth.Object);
        await using var provider = services.BuildServiceProvider();
        var queue = new PasswordResetRequestQueue(Options.Create(new PasswordResetOptions()));
        using var worker = new PasswordResetRequestWorker(
            queue,
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<PasswordResetRequestWorker>.Instance);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            Assert.That(queue.TryEnqueue("FAILS@EXAMPLE.COM"), Is.True);
            Assert.That(queue.TryEnqueue("WORKS@EXAMPLE.COM"), Is.True);

            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (queue.PendingCount > 0 && DateTime.UtcNow < deadline)
                await Task.Delay(20);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        Assert.That(queue.PendingCount, Is.EqualTo(0), "both items were finished");
        Assert.That(processed, Is.EqualTo(new[] { "WORKS@EXAMPLE.COM" }));
    }
}
