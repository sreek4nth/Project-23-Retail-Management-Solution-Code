using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Interfaces;

public interface IAuditLogService
{
    Task LogAsync(
        AuditAction action,
        string entityType,
        string description,
        Guid? entityId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Stages an audit entry on the caller's DbContext WITHOUT calling
    /// SaveChangesAsync. The caller's transaction commits it atomically with
    /// the financial entities. Exceptions propagate (no swallowing) so that a
    /// failed audit write rolls back the whole posting.
    /// </summary>
    void LogInTransaction(
        AuditAction action,
        string entityType,
        string description,
        Guid? entityId = null);
}
