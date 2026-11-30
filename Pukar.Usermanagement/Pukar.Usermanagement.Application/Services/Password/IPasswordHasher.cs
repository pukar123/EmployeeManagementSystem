namespace Pukar.Usermanagement.Application.Services.Password;

public interface IPasswordHasher
{
    string HashPassword(string password);

    bool VerifyPassword(string password, string passwordHash);

    /// <summary>
    /// A fixed hash of a random value, made once per process with the same work factor as <see cref="HashPassword"/>.
    /// Sign-in checks the password against it when there is no active account (B13), so an unknown email costs the
    /// same one password check as a real one.
    /// </summary>
    string DummyHash { get; }
}
