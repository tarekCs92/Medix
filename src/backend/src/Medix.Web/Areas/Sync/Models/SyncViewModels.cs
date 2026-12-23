using Medix.Modules.Identity.Contracts;
using Medix.Modules.Identity.Features;
using Medix.Modules.Sync.Features;
using Medix.SharedKernel;

namespace Medix.Web.Areas.Sync.Models;

public sealed class SyncIndexViewModel
{
    public required EdgeSyncStatusDto Status { get; init; }
    public IReadOnlyList<OutboxItemDto> Outbox { get; init; } = [];
    public IReadOnlyList<EdgeNodeDto> Nodes { get; init; } = [];
    public IReadOnlyList<BranchSummary> Branches { get; init; } = [];
    public IReadOnlyList<SyncConflictDto> Conflicts { get; init; } = [];
    public bool CanManageSettings { get; init; }
    public NodeActivationCreatedDto? CreatedActivation { get; init; }
    public BackupStatusDto? BackupStatus { get; init; }
    public EdgeUpdateStatusDto? UpdateStatus { get; init; }
}

public sealed class ActivateEdgeViewModel
{
    public string CloudUrl { get; set; } = "";
    public string ActivationCode { get; set; } = "";
    public string NodeName { get; set; } = Environment.MachineName;
    public bool IsAuthenticated { get; set; }
    public bool AlreadyActivated { get; set; }
}
