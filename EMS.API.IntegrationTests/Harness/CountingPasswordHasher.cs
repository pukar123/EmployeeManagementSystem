using Pukar.Usermanagement.Application.Services.Password;

namespace EMS.API.IntegrationTests.Harness;

/// <summary>
/// Wraps the API's real password hasher and counts password checks (B13), so tests compare the work done for known
/// and unknown emails by counting BCrypt checks instead of measuring time.
/// </summary>
internal sealed class CountingPasswordHasher : IPasswordHasher
{
    private readonly IPasswordHasher _inner;
    private int _verifyCount;

    public CountingPasswordHasher(IPasswordHasher inner)
    {
        _inner = inner;
    }

    /// <summary>Password checks made so far.</summary>
    public int VerifyCount => Volatile.Read(ref _verifyCount);

    public string DummyHash => _inner.DummyHash;

    public string HashPassword(string password) => _inner.HashPassword(password);

    public bool VerifyPassword(string password, string passwordHash)
    {
        Interlocked.Increment(ref _verifyCount);
        return _inner.VerifyPassword(password, passwordHash);
    }
}
