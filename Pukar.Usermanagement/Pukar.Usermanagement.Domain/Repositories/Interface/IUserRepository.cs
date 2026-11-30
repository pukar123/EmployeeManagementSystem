using Pukar.Usermanagement.Domain.DbModels;

namespace Pukar.Usermanagement.Domain.Repositories.Interface;

public interface IUserRepository : IBaseRepository<User>
{
    Task<User?> GetByNormalizedEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);

    /// <summary>
    /// Re-reads a tracked user's values from the database, discarding unsaved changes, so a read-modify-write
    /// (e.g. the sign-in lockout fields, B13) starts from fresh values.
    /// </summary>
    Task ReloadAsync(User user, CancellationToken cancellationToken = default);
}
