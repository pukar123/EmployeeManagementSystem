using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pukar.Usermanagement.API.RateLimiting;
using Pukar.Usermanagement.Application.Options;
using Pukar.Usermanagement.Contracts.Auth;

namespace Pukar.Usermanagement.API.Filters;

/// <summary>
/// Per-(email, client address) rate limit for forgot-password. Runs after model binding (the rate limiter
/// middleware cannot read the body), turns the bound <c>Email</c> and the connection's remote address into a
/// hashed counter key and takes a permit from <see cref="AuthEmailRateLimiter"/>. Keyed by address too (B13), so
/// requests from one address can never block the same email from another. A blank or over-long email gets no
/// counter (the per-IP limit still applies and the service returns its normal answer). A rejection writes the
/// shared 429 response. Sign-in no longer uses this filter: its failures are counted by the sign-in service.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class EmailRateLimitAttribute : Attribute, IAsyncActionFilter
{
    public EmailRateLimitAttribute(string policyName)
    {
        PolicyName = policyName;
    }

    public string PolicyName { get; }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var services = context.HttpContext.RequestServices;
        var settings = services.GetRequiredService<IOptions<AuthRateLimitingOptions>>().Value;
        var partitionKey = AuthEmailRateLimiter.PartitionKeyFor(
            FindEmail(context.ActionArguments.Values),
            ClientIpPartitionKey.From(context.HttpContext));

        if (!settings.Enabled || partitionKey is null)
        {
            await next();
            return;
        }

        var limiter = services.GetRequiredService<AuthEmailRateLimiter>();
        using var lease = limiter.AttemptAcquire(PolicyName, partitionKey);
        if (!lease.IsAcquired)
        {
            await AuthRateLimitRejectionWriter.WriteAsync(
                context.HttpContext,
                lease,
                limiter.WindowFor(PolicyName),
                PolicyName,
                context.HttpContext.RequestAborted);
            context.Result = new EmptyResult();
            return;
        }

        await next();
    }

    private static string? FindEmail(IEnumerable<object?> arguments)
    {
        foreach (var argument in arguments)
        {
            if (argument is ForgotPasswordRequestModel forgot)
                return forgot.Email;
        }

        return null;
    }
}
