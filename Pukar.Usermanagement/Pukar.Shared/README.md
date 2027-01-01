# Pukar.Shared

Shared **string helpers**, **business-rule exceptions**, and **email normalization** used by:

- `EMS.Domain` / `EMS.Application` / `EMS.API`
- `Pukar.Usermanagement.*`

Single implementation: add behavior here once, reference `Pukar.Shared` from any layer that needs it.

## Contents

| Type | Purpose |
|------|---------|
| `StringHelper` | `NormalizeOptional` / `NormalizeRequired`, email validation, string comparisons |
| `BusinessRuleException` | Domain/application rule violations surfaced to API clients |
| `DuplicateEmailException` | Registration conflict (email already used) |
| `EmailNormalizer` | Upper-invariant email for lookups |
| `Authorization.AdminRoles` | B30: the one "is this caller an admin" rule (ADMIN or ADMINISTRATOR, any case) and the one helper that reads role claims (`ClaimTypes.Role` and `roles`). EMS uses it through `AdminLevelAccess` and `AdminClaimCheck`; User Management through its admin policies and `InvitationService` |

Namespace: `Pukar.Shared` (`Pukar.Shared.Authorization` for `AdminRoles`).
