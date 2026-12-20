namespace Medix.Modules.Treasury.Contracts;

public sealed record OpenShiftInfo(
    Guid Id,
    Guid BranchId,
    Guid UserId,
    string Number,
    string? TerminalName,
    DateTimeOffset OpenedAt,
    decimal OpeningCash);

public sealed record RecordCashMovementInput(
    Guid BranchId,
    Guid ShiftId,
    string Type,
    string Method,
    decimal Amount,
    string DocType,
    Guid DocId,
    DateTimeOffset OccurredAt,
    string? Note);

/// <summary>Public contract for querying shifts and posting cash movements inside the caller's shared SQL transaction.</summary>
public interface ITreasuryService
{
    Task<OpenShiftInfo?> GetOpenShiftAsync(Guid branchId, Guid userId, CancellationToken cancellationToken);

    Task RecordCashMovementsAsync(
        IReadOnlyList<RecordCashMovementInput> movements,
        CancellationToken cancellationToken);
}
