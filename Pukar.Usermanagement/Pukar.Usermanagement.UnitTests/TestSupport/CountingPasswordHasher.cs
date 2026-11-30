using Pukar.Usermanagement.Application.Services.Password;

namespace Pukar.Usermanagement.UnitTests.TestSupport;

/// <summary>
/// A fast stand-in for BCrypt that records every password check and the hash it was checked against, so tests
/// count checks instead of measuring time.
/// </summary>
internal sealed class CountingPasswordHasher : IPasswordHasher
{
    private const string Prefix = "fake-hash$";
    private readonly List<string> _verifiedAgainst = [];

    public string DummyHash { get; } = Prefix + "dummy-" + Guid.NewGuid().ToString("N");

    /// <summary>The hash each check used, oldest first.</summary>
    public IReadOnlyList<string> VerifiedAgainst
    {
        get
        {
            lock (_verifiedAgainst)
                return _verifiedAgainst.ToList();
        }
    }

    public int VerifyCount => VerifiedAgainst.Count;

    public string HashPassword(string password) => Prefix + password;

    public bool VerifyPassword(string password, string passwordHash)
    {
        lock (_verifiedAgainst)
            _verifiedAgainst.Add(passwordHash);
        return passwordHash == Prefix + password;
    }
}
