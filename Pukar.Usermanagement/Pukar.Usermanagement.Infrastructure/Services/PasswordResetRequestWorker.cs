using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pukar.Usermanagement.Application.Services.Auth;

namespace Pukar.Usermanagement.Infrastructure.Services;

/// <summary>
/// Background part of forgot-password (B13): takes each queued email and runs
/// <see cref="IAuthService.ProcessPasswordResetRequestAsync"/> in its own scope. One failure is logged (without the
/// email) and never stops the worker.
/// </summary>
public sealed class PasswordResetRequestWorker : BackgroundService
{
    private readonly IPasswordResetRequestQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PasswordResetRequestWorker> _logger;

    public PasswordResetRequestWorker(
        IPasswordResetRequestQueue queue,
        IServiceScopeFactory scopeFactory,
        ILogger<PasswordResetRequestWorker> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            string normalizedEmail;
            try
            {
                normalizedEmail = await _queue.DequeueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                using var scope = _scopeFactory.CreateScope();
                var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
                await auth.ProcessPasswordResetRequestAsync(normalizedEmail, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Error type only: the exception text could contain the email address.
                _logger.LogError("A forgot-password request could not be processed ({ErrorType}).", ex.GetType().Name);
            }
            finally
            {
                _queue.MarkProcessed();
            }
        }
    }
}
