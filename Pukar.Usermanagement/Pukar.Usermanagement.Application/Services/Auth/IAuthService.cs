using Pukar.Usermanagement.Contracts.Auth;

namespace Pukar.Usermanagement.Application.Services.Auth;

public interface IAuthService
{
    Task<AuthResponseModel> RegisterAsync(RegisterRequestModel request, string? clientInfo, CancellationToken cancellationToken = default);

    /// <summary>
    /// Password sign-in. <paramref name="clientAddress"/> is the connection's remote address, used for the
    /// per-(email, address) failure limit (B13). Throws <see cref="Pukar.Shared.TooManyAttemptsException"/> when either
    /// sign-in protection tier refuses the attempt.
    /// </summary>
    Task<AuthResponseModel> LoginAsync(LoginRequestModel request, string? clientInfo, string? clientAddress, CancellationToken cancellationToken = default);

    Task<AuthResponseModel> RefreshAsync(RefreshTokenRequestModel request, string? clientInfo, CancellationToken cancellationToken = default);

    Task RevokeRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default);

    Task ChangePasswordAsync(int userId, ChangePasswordRequestModel request, CancellationToken cancellationToken = default);

    /// <summary>Queues a forgot-password request for the background worker and returns straight away (B13).</summary>
    Task RequestPasswordResetAsync(ForgotPasswordRequestModel request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Background part of forgot-password: for an active account (and outside the cooldown) revokes old tokens,
    /// creates a token and emails the link. Does nothing for an unknown or inactive email.
    /// </summary>
    Task ProcessPasswordResetRequestAsync(string normalizedEmail, CancellationToken cancellationToken = default);

    Task ResetPasswordAsync(ResetPasswordRequestModel request, CancellationToken cancellationToken = default);
}
