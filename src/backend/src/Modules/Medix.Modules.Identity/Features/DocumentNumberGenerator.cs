using Medix.Infrastructure.Persistence;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Identity.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Medix.Modules.Identity.Features;

internal sealed class BranchDirectory(IdentityDbContext db, ITenantContext context) : IBranchDirectory
{
    public Task<BranchSummary?> FindByIdAsync(Guid branchId, CancellationToken cancellationToken) =>
        db.Branches.AsNoTracking()
            .Where(b => b.Id == branchId)
            .Select(b => new BranchSummary(b.Id, b.Code, b.Name, b.IsMain, b.IsActive))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<BranchSummary?> ResolveBranchAsync(Guid? requestedBranchId, CancellationToken cancellationToken)
    {
        if (requestedBranchId is { } req && req != Guid.Empty)
        {
            return await FindByIdAsync(req, cancellationToken);
        }

        if (context.BranchId is { } current && current != Guid.Empty)
        {
            var found = await FindByIdAsync(current, cancellationToken);
            if (found is { IsActive: true })
            {
                return found;
            }
        }

        return await db.Branches.AsNoTracking()
            .Where(b => b.IsActive)
            .OrderByDescending(b => b.IsMain)
            .ThenBy(b => b.Code)
            .Select(b => new BranchSummary(b.Id, b.Code, b.Name, b.IsMain, b.IsActive))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<BranchSummary>> ListActiveAsync(CancellationToken cancellationToken) =>
        await db.Branches.AsNoTracking()
            .Where(b => b.IsActive)
            .OrderByDescending(b => b.IsMain)
            .ThenBy(b => b.Code)
            .Select(b => new BranchSummary(b.Id, b.Code, b.Name, b.IsMain, b.IsActive))
            .ToListAsync(cancellationToken);
}

internal sealed class DocumentNumberGenerator(IdentityDbContext db, ISharedSqlSession sqlSession)
    : IDocumentNumberGenerator
{
    public async Task<string> NextNumberAsync(
        Guid branchId,
        string docType,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken)
    {
        string prefix = DocumentTypes.PrefixFor(docType);
        await sqlSession.EnlistAsync(db, cancellationToken);

        string branchCode = await db.Branches.AsNoTracking()
            .Where(b => b.Id == branchId)
            .Select(b => b.Code)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException($"Branch '{branchId}' was not found for document numbering.");

        int year = occurredAt.Year;
        int seq = await NextSequenceValueAsync(branchId, docType, year, cancellationToken);
        return $"{branchCode}-{prefix}{year % 100:00}-{seq:000000}";
    }

    private async Task<int> NextSequenceValueAsync(Guid branchId, string docType, int year, CancellationToken ct)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
        {
            await conn.OpenAsync(ct);
        }

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = sqlSession.CurrentTransaction ?? db.Database.CurrentTransaction?.GetDbTransaction();
        cmd.CommandText = """
            DECLARE @out TABLE (next_val INT);

            MERGE [identity].[document_sequences] WITH (HOLDLOCK) AS target
            USING (SELECT @branchId AS branch_id, @docType AS doc_type, @year AS [year]) AS src
               ON target.branch_id = src.branch_id
              AND target.doc_type = src.doc_type
              AND target.[year] = src.[year]
            WHEN MATCHED THEN
                UPDATE SET target.next_value = target.next_value + 1
            WHEN NOT MATCHED THEN
                INSERT (branch_id, doc_type, [year], next_value)
                VALUES (src.branch_id, src.doc_type, src.[year], 1)
            OUTPUT INSERTED.next_value INTO @out;

            SELECT TOP 1 next_val FROM @out;
            """;

        var pBranch = cmd.CreateParameter();
        pBranch.ParameterName = "@branchId";
        pBranch.Value = branchId;
        cmd.Parameters.Add(pBranch);

        var pDoc = cmd.CreateParameter();
        pDoc.ParameterName = "@docType";
        pDoc.Value = docType;
        cmd.Parameters.Add(pDoc);

        var pYear = cmd.CreateParameter();
        pYear.ParameterName = "@year";
        pYear.Value = year;
        cmd.Parameters.Add(pYear);

        object? scalar = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt32(scalar, System.Globalization.CultureInfo.InvariantCulture);
    }
}
