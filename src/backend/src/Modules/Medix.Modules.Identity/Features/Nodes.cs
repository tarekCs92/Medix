using FluentValidation;
using Medix.Infrastructure.Auth;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Identity.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Identity.Features;

public sealed record EdgeNodeDto(
    Guid Id,
    Guid BranchId,
    string BranchCode,
    string BranchName,
    string Name,
    string Status,
    string? AppVersion,
    int ClockOffsetMs,
    DateTimeOffset? LastSeenAt,
    DateTimeOffset? LastPushAt,
    DateTimeOffset? LastPullAt,
    int PendingOutboxCount,
    DateTimeOffset? ActivationExpiresAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset? RevokedAt);

public sealed record CreateNodeActivationRequest(Guid BranchId, string Name);

public sealed record NodeActivationCreatedDto(
    Guid NodeId,
    Guid BranchId,
    string BranchCode,
    string BranchName,
    string Name,
    string ActivationCode,
    DateTimeOffset ExpiresAt);

public sealed class CreateNodeActivationValidator : AbstractValidator<CreateNodeActivationRequest>
{
    public CreateNodeActivationValidator()
    {
        RuleFor(x => x.BranchId).NotEmpty().WithMessage("اختر الفرع");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100).WithMessage("اكتب اسم الجهاز");
    }
}

public sealed class ListNodesHandler(IdentityDbContext db)
{
    public async Task<IReadOnlyList<EdgeNodeDto>> Handle(CancellationToken ct)
    {
        var branches = await db.Branches.AsNoTracking()
            .ToDictionaryAsync(b => b.Id, b => (b.Code, b.Name), ct);

        var rows = await db.Nodes.AsNoTracking()
            .OrderByDescending(n => n.Status == EdgeNodeStatus.Active)
            .ThenByDescending(n => n.CreatedAt)
            .ToListAsync(ct);

        return rows.Select(n =>
        {
            branches.TryGetValue(n.BranchId, out var br);
            return new EdgeNodeDto(
                n.Id,
                n.BranchId,
                br.Code ?? "",
                br.Name ?? "",
                n.Name,
                n.Status,
                n.AppVersion,
                n.ClockOffsetMs,
                n.LastSeenAt,
                n.LastPushAt,
                n.LastPullAt,
                n.PendingOutboxCount,
                n.ActivationExpiresAt,
                n.CreatedAt,
                n.RevokedAt);
        }).ToList();
    }
}

public sealed class CreateNodeActivationHandler(
    IdentityDbContext db,
    ITenantContext tenantContext,
    TimeProvider clock)
{
    public static readonly TimeSpan ActivationTtl = TimeSpan.FromHours(24);

    public async Task<Result<NodeActivationCreatedDto>> Handle(CreateNodeActivationRequest request, CancellationToken ct)
    {
        if (tenantContext.TenantId is not { } tenantId)
        {
            return Error.Unauthorized("identity.no_tenant", "لا توجد صيدلية في السياق الحالي");
        }

        var branch = await db.Branches.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == request.BranchId && b.IsActive, ct);

        if (branch is null)
        {
            return Error.NotFound("identity.branch_not_found", "الفرع غير موجود أو غير نشط");
        }

        var now = clock.GetUtcNow();

        // Expire older pending codes for the same branch so only the latest code works.
        var oldPending = await db.Nodes
            .Where(n => n.BranchId == branch.Id && n.Status == EdgeNodeStatus.Pending)
            .ToListAsync(ct);

        foreach (var old in oldPending)
        {
            old.Status = EdgeNodeStatus.Revoked;
            old.ActivationCodeHash = null;
            old.RevokedAt = now;
            old.UpdatedAt = now;
        }

        string rawCode = EdgeNode.GenerateActivationCode();
        string normalized = EdgeNode.NormalizeActivationCode(rawCode);
        var expiresAt = now.Add(ActivationTtl);

        var node = new EdgeNode
        {
            TenantId = tenantId,
            BranchId = branch.Id,
            Name = request.Name.Trim(),
            Status = EdgeNodeStatus.Pending,
            ActivationCodeHash = EdgeNode.HashSecret(normalized),
            ActivationExpiresAt = expiresAt,
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = tenantContext.UserId,
        };

        db.Nodes.Add(node);
        await db.SaveChangesAsync(ct);

        return new NodeActivationCreatedDto(
            node.Id,
            branch.Id,
            branch.Code,
            branch.Name,
            node.Name,
            rawCode,
            expiresAt);
    }
}

public sealed class RevokeNodeHandler(IdentityDbContext db, TimeProvider clock)
{
    public async Task<Result> Handle(Guid nodeId, CancellationToken ct)
    {
        var node = await db.Nodes.FirstOrDefaultAsync(n => n.Id == nodeId, ct);
        if (node is null)
        {
            return Error.NotFound("identity.node_not_found", "الجهاز غير موجود");
        }

        if (node.Status == EdgeNodeStatus.Revoked)
        {
            return Result.Success();
        }

        var now = clock.GetUtcNow();
        node.Status = EdgeNodeStatus.Revoked;
        node.ActivationCodeHash = null;
        node.SecretHash = null;
        node.RevokedAt = now;
        node.UpdatedAt = now;

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class NodeDirectory(IdentityDbContext db, TimeProvider clock) : INodeDirectory
{
    public async Task<Result<ActivatedNodeResult>> ActivateAsync(
        string activationCode,
        string? nodeName,
        string? appVersion,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(activationCode))
        {
            return Error.Validation("sync.invalid_activation_code", "كود التفعيل غير صحيح");
        }

        string normalized = EdgeNode.NormalizeActivationCode(activationCode);
        string codeHash = EdgeNode.HashSecret(normalized);
        var now = clock.GetUtcNow();

        var node = await db.Nodes.IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                n => n.ActivationCodeHash == codeHash && n.Status == EdgeNodeStatus.Pending,
                cancellationToken);

        if (node is null)
        {
            return Error.Unauthorized("sync.invalid_activation_code", "كود التفعيل غير صحيح أو مستخدم من قبل");
        }

        if (node.ActivationExpiresAt is null || node.ActivationExpiresAt <= now)
        {
            return Error.Unauthorized("sync.activation_expired", "كود التفعيل منتهي الصلاحية، اطلب كود جديد من لوحة السحابة");
        }

        var branch = await db.Branches.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == node.BranchId && b.TenantId == node.TenantId && !b.IsDeleted, cancellationToken);

        if (branch is null)
        {
            return Error.NotFound("identity.branch_not_found", "الفرع غير موجود");
        }

        // Single active Edge node per branch (MVP): revoke any previous active node on this branch.
        var previousActive = await db.Nodes.IgnoreQueryFilters()
            .Where(n => n.TenantId == node.TenantId && n.BranchId == node.BranchId && n.Status == EdgeNodeStatus.Active && n.Id != node.Id)
            .ToListAsync(cancellationToken);

        foreach (var prev in previousActive)
        {
            prev.Status = EdgeNodeStatus.Revoked;
            prev.SecretHash = null;
            prev.RevokedAt = now;
            prev.UpdatedAt = now;
        }

        string rawSecret = EdgeNode.GenerateSecret();
        node.Status = EdgeNodeStatus.Active;
        node.ActivationCodeHash = null;
        node.ActivationExpiresAt = null;
        node.SecretHash = EdgeNode.HashSecret(rawSecret);
        if (!string.IsNullOrWhiteSpace(nodeName))
        {
            node.Name = nodeName.Trim().Length > 100 ? nodeName.Trim()[..100] : nodeName.Trim();
        }

        node.AppVersion = string.IsNullOrWhiteSpace(appVersion) ? null : appVersion.Trim();
        node.LastSeenAt = now;
        node.UpdatedAt = now;

        await db.SaveChangesAsync(cancellationToken);

        return new ActivatedNodeResult(node.Id, rawSecret, node.TenantId, branch.Id, branch.Code, branch.Name, node.Name);
    }

    public async Task<Result<NodeCredentialInfo>> VerifyCredentialsAsync(
        Guid nodeId,
        string nodeSecret,
        CancellationToken cancellationToken)
    {
        var node = await db.Nodes.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(n => n.Id == nodeId && n.Status == EdgeNodeStatus.Active, cancellationToken);

        if (node is null || !EdgeNode.VerifyHash(nodeSecret, node.SecretHash))
        {
            return Error.Unauthorized("sync.invalid_node_credentials", "بيانات الجهاز غير صحيحة أو تم إيقاف الجهاز");
        }

        var branch = await db.Branches.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == node.BranchId && b.TenantId == node.TenantId && !b.IsDeleted, cancellationToken);

        if (branch is null)
        {
            return Error.NotFound("identity.branch_not_found", "الفرع غير موجود");
        }

        return new NodeCredentialInfo(node.Id, node.TenantId, branch.Id, branch.Code, branch.Name, node.Name);
    }

    public async Task RecordHeartbeatAsync(
        Guid nodeId,
        string? appVersion,
        int clockOffsetMs,
        int pendingOutboxCount,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await db.Nodes.IgnoreQueryFilters()
            .Where(n => n.Id == nodeId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(n => n.LastSeenAt, now)
                .SetProperty(n => n.UpdatedAt, now)
                .SetProperty(n => n.AppVersion, appVersion)
                .SetProperty(n => n.ClockOffsetMs, clockOffsetMs)
                .SetProperty(n => n.PendingOutboxCount, pendingOutboxCount), cancellationToken);
    }

    public async Task RecordPushAsync(Guid nodeId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await db.Nodes.IgnoreQueryFilters()
            .Where(n => n.Id == nodeId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(n => n.LastPushAt, now)
                .SetProperty(n => n.LastSeenAt, now)
                .SetProperty(n => n.UpdatedAt, now), cancellationToken);
    }

    public async Task RecordPullAsync(Guid nodeId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await db.Nodes.IgnoreQueryFilters()
            .Where(n => n.Id == nodeId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(n => n.LastPullAt, now)
                .SetProperty(n => n.LastSeenAt, now)
                .SetProperty(n => n.UpdatedAt, now), cancellationToken);
    }
}

internal sealed class NodeTokenValidator(IdentityDbContext db) : INodeTokenValidator
{
    public Task<bool> IsActiveAsync(Guid tenantId, Guid nodeId, CancellationToken ct) =>
        db.Nodes.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(n => n.Id == nodeId && n.TenantId == tenantId && n.Status == EdgeNodeStatus.Active, ct);
}
