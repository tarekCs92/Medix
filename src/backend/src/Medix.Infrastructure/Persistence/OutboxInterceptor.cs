using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace Medix.Infrastructure.Persistence;

public sealed record OutboxRecord(
    Guid MessageId,
    string Type,
    Guid AggregateId,
    int SchemaVersion,
    string PayloadJson,
    DateTimeOffset CreatedAt);

public interface IOutboxCollector
{
    IReadOnlyList<OutboxRecord> Collect(DbContext context, Guid? nodeId, DateTimeOffset now);
}

/// <summary>
/// Captures Edge-mode mutations as state-based messages and writes them into [sync].[outbox]
/// inside the same SQL Server transaction as the business write.
/// </summary>
public sealed class OutboxInterceptor(
    IOptions<MedixOptions> options,
    IEdgeRuntimeState edgeState,
    ISharedSqlSession session,
    TimeProvider clock,
    IOutboxCollector? collector = null,
    ISyncTrigger? trigger = null) : SaveChangesInterceptor
{
    private const string InsertSql = """
        INSERT INTO [sync].[outbox]
            ([message_id], [type], [aggregate_id], [schema_version], [payload], [created_at], [status], [attempts])
        VALUES
            (@messageId, @type, @aggregateId, @schemaVersion, @payload, @createdAt, N'pending', 0);
        """;

    private sealed class PendingOutboxState
    {
        public required IReadOnlyList<OutboxRecord> Records { get; init; }
        public bool OwnsTransaction { get; set; }
        public IDbContextTransaction? OwnedTransaction { get; set; }
    }

    private readonly ConditionalWeakTable<DbContext, PendingOutboxState> _pending = new();

    private bool ShouldIntercept(DbContext? context) =>
        context is not null
        && options.Value.Mode == AppMode.Edge
        && !SyncApplyScope.IsApplying
        && collector is not null
        && (context is not ModuleDbContext mod || !string.Equals(mod.Schema, "sync", StringComparison.OrdinalIgnoreCase));

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (!ShouldIntercept(eventData.Context))
        {
            return base.SavingChanges(eventData, result);
        }

        var context = eventData.Context!;
        var records = collector!.Collect(context, edgeState.NodeId ?? options.Value.NodeId, edgeState.GetCorrectedUtcNow(clock));
        if (records.Count == 0)
        {
            return base.SavingChanges(eventData, result);
        }

        var state = new PendingOutboxState { Records = records };
        if (context.Database.CurrentTransaction is null && session.CurrentTransaction is null)
        {
            state.OwnedTransaction = context.Database.BeginTransaction();
            state.OwnsTransaction = true;
        }

        _pending.Remove(context);
        _pending.Add(context, state);
        return base.SavingChanges(eventData, result);
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (!ShouldIntercept(eventData.Context))
        {
            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        var context = eventData.Context!;
        var records = collector!.Collect(context, edgeState.NodeId ?? options.Value.NodeId, edgeState.GetCorrectedUtcNow(clock));
        if (records.Count == 0)
        {
            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        var state = new PendingOutboxState { Records = records };
        if (context.Database.CurrentTransaction is null && session.CurrentTransaction is null)
        {
            state.OwnedTransaction = await context.Database.BeginTransactionAsync(cancellationToken);
            state.OwnsTransaction = true;
        }

        _pending.Remove(context);
        _pending.Add(context, state);
        return await base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        if (eventData.Context is not { } context || !_pending.TryGetValue(context, out var state))
        {
            return base.SavedChanges(eventData, result);
        }

        _pending.Remove(context);
        try
        {
            InsertRecords(context, state.Records);
            if (state.OwnsTransaction && state.OwnedTransaction is not null)
            {
                state.OwnedTransaction.Commit();
            }

            trigger?.NotifyPendingChanges();
        }
        catch
        {
            if (state.OwnsTransaction && state.OwnedTransaction is not null)
            {
                state.OwnedTransaction.Rollback();
            }

            throw;
        }
        finally
        {
            state.OwnedTransaction?.Dispose();
        }

        return base.SavedChanges(eventData, result);
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is not { } context || !_pending.TryGetValue(context, out var state))
        {
            return await base.SavedChangesAsync(eventData, result, cancellationToken);
        }

        _pending.Remove(context);
        try
        {
            await InsertRecordsAsync(context, state.Records, cancellationToken);
            if (state.OwnsTransaction && state.OwnedTransaction is not null)
            {
                await state.OwnedTransaction.CommitAsync(cancellationToken);
            }

            trigger?.NotifyPendingChanges();
        }
        catch
        {
            if (state.OwnsTransaction && state.OwnedTransaction is not null)
            {
                try
                {
                    await state.OwnedTransaction.RollbackAsync(cancellationToken);
                }
                catch
                {
                    // Transaction may already be broken.
                }
            }

            throw;
        }
        finally
        {
            if (state.OwnedTransaction is not null)
            {
                await state.OwnedTransaction.DisposeAsync();
            }
        }

        return await base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        if (eventData.Context is { } context && _pending.TryGetValue(context, out var state))
        {
            _pending.Remove(context);
            if (state.OwnsTransaction && state.OwnedTransaction is not null)
            {
                try
                {
                    state.OwnedTransaction.Rollback();
                }
                catch
                {
                    // Ignore rollback errors on failed connection.
                }

                state.OwnedTransaction.Dispose();
            }
        }

        base.SaveChangesFailed(eventData);
    }

    public override async Task SaveChangesFailedAsync(
        DbContextErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } context && _pending.TryGetValue(context, out var state))
        {
            _pending.Remove(context);
            if (state.OwnsTransaction && state.OwnedTransaction is not null)
            {
                try
                {
                    await state.OwnedTransaction.RollbackAsync(cancellationToken);
                }
                catch
                {
                    // Ignore rollback errors on failed connection.
                }

                await state.OwnedTransaction.DisposeAsync();
            }
        }

        await base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    private void InsertRecords(DbContext context, IReadOnlyList<OutboxRecord> records)
    {
        var conn = context.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
        {
            conn.Open();
        }

        DbTransaction? tx = context.Database.CurrentTransaction?.GetDbTransaction() ?? session.CurrentTransaction;
        foreach (var record in records)
        {
            using var cmd = CreateCommand(conn, tx, record);
            cmd.ExecuteNonQuery();
        }
    }

    private async Task InsertRecordsAsync(DbContext context, IReadOnlyList<OutboxRecord> records, CancellationToken ct)
    {
        var conn = context.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
        {
            await conn.OpenAsync(ct);
        }

        DbTransaction? tx = context.Database.CurrentTransaction?.GetDbTransaction() ?? session.CurrentTransaction;
        foreach (var record in records)
        {
            await using var cmd = CreateCommand(conn, tx, record);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static DbCommand CreateCommand(DbConnection conn, DbTransaction? tx, OutboxRecord record)
    {
        var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = InsertSql;

        AddParam(cmd, "@messageId", record.MessageId);
        AddParam(cmd, "@type", record.Type);
        AddParam(cmd, "@aggregateId", record.AggregateId);
        AddParam(cmd, "@schemaVersion", record.SchemaVersion);
        AddParam(cmd, "@payload", record.PayloadJson);
        AddParam(cmd, "@createdAt", record.CreatedAt);
        return cmd;
    }

    private static void AddParam(DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }
}
