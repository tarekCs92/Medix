using Medix.Infrastructure.Persistence;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Identity.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace Medix.Modules.Identity.Features;

internal sealed class BranchDirectory(
    IdentityDbContext db,
    ITenantContext context,
    ISharedSqlSession sqlSession,
    IOptions<MedixOptions> options,
    IEdgeRuntimeState edgeState) : IBranchDirectory
{
    public async Task<BranchSummary?> FindByIdAsync(Guid branchId, CancellationToken cancellationToken)
    {
        await sqlSession.EnlistAsync(db, cancellationToken);

        var b = await db.Branches.AsNoTracking()
            .Where(x => x.Id == branchId)
            .Select(x => new { x.Id, x.Code, x.Name, x.IsMain, x.IsActive, x.Settings, x.Address, x.Phone })
            .FirstOrDefaultAsync(cancellationToken);

        return b is null ? null : new BranchSummary(b.Id, b.Code, b.Name, b.IsMain, b.IsActive, BranchSettings.Parse(b.Settings), b.Address, b.Phone);
    }

    public async Task<BranchSummary?> ResolveBranchAsync(Guid? requestedBranchId, CancellationToken cancellationToken)
    {
        await sqlSession.EnlistAsync(db, cancellationToken);

        if (requestedBranchId is { } req && req != Guid.Empty)
        {
            return await CanAccessBranchAsync(req, cancellationToken)
                ? await FindByIdAsync(req, cancellationToken)
                : null;
        }

        if (options.Value.Mode == AppMode.Edge && (edgeState.BranchId ?? options.Value.EdgeBranchId) is { } edgeBranchId && edgeBranchId != Guid.Empty)
        {
            var foundEdge = await FindByIdAsync(edgeBranchId, cancellationToken);
            if (foundEdge is { IsActive: true })
            {
                return foundEdge;
            }
        }

        if (context.BranchId is { } current && current != Guid.Empty)
        {
            var found = await FindByIdAsync(current, cancellationToken);
            if (found is { IsActive: true })
            {
                return found;
            }
        }

        if (!string.IsNullOrWhiteSpace(options.Value.DefaultBranchCode))
        {
            string normalizedCode = Branch.NormalizeCode(options.Value.DefaultBranchCode);
            var configured = await db.Branches.AsNoTracking()
                .Where(b => b.IsActive && b.Code == normalizedCode)
                .Select(b => new { b.Id, b.Code, b.Name, b.IsMain, b.IsActive, b.Settings, b.Address, b.Phone })
                .FirstOrDefaultAsync(cancellationToken);

            if (configured is not null)
            {
                return new BranchSummary(configured.Id, configured.Code, configured.Name, configured.IsMain, configured.IsActive, BranchSettings.Parse(configured.Settings), configured.Address, configured.Phone);
            }
        }

        var main = await db.Branches.AsNoTracking()
            .Where(b => b.IsActive)
            .OrderByDescending(b => b.IsMain)
            .ThenBy(b => b.Code)
            .Select(b => new { b.Id, b.Code, b.Name, b.IsMain, b.IsActive, b.Settings, b.Address, b.Phone })
            .FirstOrDefaultAsync(cancellationToken);

        return main is null ? null : new BranchSummary(main.Id, main.Code, main.Name, main.IsMain, main.IsActive, BranchSettings.Parse(main.Settings), main.Address, main.Phone);
    }

    /// <summary>A user with assigned branches can only ask for those; owners and background work see all.</summary>
    private async Task<bool> CanAccessBranchAsync(Guid branchId, CancellationToken cancellationToken)
    {
        if (context.UserId is not { } userId || context.IsOwner)
        {
            return true;
        }

        var assigned = await db.UserBranches.AsNoTracking()
            .Where(ub => ub.UserId == userId)
            .Select(ub => ub.BranchId)
            .ToListAsync(cancellationToken);
        return assigned.Count == 0 || assigned.Contains(branchId);
    }

    public async Task<IReadOnlyList<BranchSummary>> ListActiveAsync(CancellationToken cancellationToken)
    {
        await sqlSession.EnlistAsync(db, cancellationToken);

        var rows = await db.Branches.AsNoTracking()
            .Where(b => b.IsActive)
            .OrderByDescending(b => b.IsMain)
            .ThenBy(b => b.Code)
            .Select(b => new { b.Id, b.Code, b.Name, b.IsMain, b.IsActive, b.Settings, b.Address, b.Phone })
            .ToListAsync(cancellationToken);

        return rows.Select(b => new BranchSummary(b.Id, b.Code, b.Name, b.IsMain, b.IsActive, BranchSettings.Parse(b.Settings), b.Address, b.Phone)).ToList();
    }
}

internal sealed class DocumentNumberGenerator(
    IdentityDbContext db,
    ISharedSqlSession sqlSession,
    IOptions<MedixOptions> options,
    IEdgeRuntimeState edgeState)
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
        await EnsureBranchWriterAsync(branchId, cancellationToken);

        string branchCode = await db.Branches.AsNoTracking()
            .Where(b => b.Id == branchId)
            .Select(b => b.Code)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException($"Branch '{branchId}' was not found for document numbering.");

        int year = CairoTime.ToCairo(occurredAt).Year;
        int seq = await NextSequenceValueAsync(branchId, docType, year, cancellationToken);
        return $"{branchCode}-{prefix}{year % 100:00}-{seq:000000}";
    }

    /// <summary>
    /// Single writer per branch: a branch with an active Edge node is written only on that node,
    /// and an Edge node writes only its own branch. Every posted document passes through here.
    /// </summary>
    private async Task EnsureBranchWriterAsync(Guid branchId, CancellationToken cancellationToken)
    {
        if (options.Value.Mode == AppMode.Edge)
        {
            Guid? ownBranch = edgeState.BranchId ?? options.Value.EdgeBranchId;
            if (ownBranch is { } own && own != Guid.Empty && own != branchId)
            {
                throw new BusinessRuleException(Error.Conflict(
                    "sync.other_branch",
                    "الجهاز ده خاص بفرع تاني، سجّل العملية من جهاز الفرع نفسه"));
            }

            return;
        }

        bool hasActiveNode = await db.Nodes.AsNoTracking()
            .AnyAsync(n => n.BranchId == branchId && n.Status == EdgeNodeStatus.Active, cancellationToken);
        if (hasActiveNode)
        {
            throw new BusinessRuleException(Error.Conflict(
                "sync.branch_on_edge",
                "الفرع ده شغال على جهاز محلي، سجّل العملية من جهاز الفرع وهتظهر هنا بعد المزامنة"));
        }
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
