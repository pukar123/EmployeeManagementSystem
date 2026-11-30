using System.Security.Cryptography;
using Pukar.Usermanagement.Application.Services.Password;

namespace Pukar.Usermanagement.Infrastructure.Services;

public sealed class BcryptPasswordHasher : IPasswordHasher
{
    private readonly Lazy<string> _dummyHash;

    public BcryptPasswordHasher()
    {
        // Made on first use, once, with the same library default work factor as real hashes.
        _dummyHash = new Lazy<string>(
            () => HashPassword(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public string DummyHash => _dummyHash.Value;

    public string HashPassword(string password)
    {
        return BCrypt.Net.BCrypt.HashPassword(password);
    }

    public bool VerifyPassword(string password, string passwordHash)
    {
        try
        {
            return BCrypt.Net.BCrypt.Verify(password, passwordHash);
        }
        catch (BCrypt.Net.SaltParseException)
        {
            // A malformed or legacy stored hash must not turn an authentication
            // failure into a server error.
            return false;
        }
    }
}
