using System.Data;
using System.Data.Common;
using Medix.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;

namespace Medix.Infrastructure.Persistence;

/// <summary>
/// Holds one scoped SQL Server connection and optional active transaction so multiple
/// module DbContexts can commit atomically inside the same database transaction.
/// </summary>
public interface ISharedSqlSession : IDisposable, IAsyncDisposable
{
    DbConnection Connection { get; }
    DbTransaction? CurrentTransaction { get; }
    Task<ISharedTransaction> BeginTransactionAsync(CancellationToken cancellationToken);
    Task EnlistAsync(DbContext db, CancellationToken cancellationToken);

    /// <summary>
    /// Takes a named SQL application lock that is held until the current shared transaction ends.
    /// Serializes read-modify-write sections (stock balances, shift totals) across requests.
    /// </summary>
    Task AcquireLockAsync(string resource, bool exclusive, CancellationToken cancellationToken);
}

/// <summary>Names of the application locks taken through <see cref="ISharedSqlSession.AcquireLockAsync"/>.</summary>
public static class SqlLockNames
{
    public static string Stock(Guid branchId) => $"medix:stock:{branchId:N}";
    public static string Shift(Guid shiftId) => $"medix:shift:{shiftId:N}";

    /// <summary>What is still due on one invoice: a return and a delivery collection must not both read it stale.</summary>
    public static string Invoice(Guid invoiceId) => $"medix:invoice:{invoiceId:N}";
    public static string Loyalty(Guid customerId) => $"medix:loyalty:{customerId:N}";
}

public interface ISharedTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
    Task RollbackAsync(CancellationToken cancellationToken);
}

internal sealed class SharedSqlSession(IConfiguration configuration) : ISharedSqlSession
{
    private readonly string _connectionString =
        configuration.GetConnectionString(PersistenceExtensions.ConnectionStringName)
        ?? throw new InvalidOperationException($"Connection string '{PersistenceExtensions.ConnectionStringName}' is missing.");

    private const int LockTimeoutMs = 15_000;

    private SqlConnection? _connection;

    public DbConnection Connection => _connection ??= new SqlConnection(_connectionString);

    public DbTransaction? CurrentTransaction { get; private set; }

    public async Task<ISharedTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        if (CurrentTransaction is not null)
        {
            throw new InvalidOperationException("A shared transaction is already active in this scope.");
        }

        if (Connection.State != ConnectionState.Open)
        {
            await Connection.OpenAsync(cancellationToken);
        }

        DbTransaction tx = await Connection.BeginTransactionAsync(cancellationToken);
        CurrentTransaction = tx;
        return new SharedTransactionHandle(this, tx);
    }

    public async Task EnlistAsync(DbContext db, CancellationToken cancellationToken)
    {
        if (CurrentTransaction is null)
        {
            return;
        }

        if (db.Database.CurrentTransaction?.GetDbTransaction() != CurrentTransaction)
        {
            await db.Database.UseTransactionAsync(CurrentTransaction, cancellationToken);
        }
    }

    public async Task AcquireLockAsync(string resource, bool exclusive, CancellationToken cancellationToken)
    {
        if (CurrentTransaction is null)
        {
            throw new InvalidOperationException("An application lock needs an active shared transaction.");
        }

        await using var cmd = Connection.CreateCommand();
        cmd.Transaction = CurrentTransaction;
        cmd.CommandText = "sp_getapplock";
        cmd.CommandType = CommandType.StoredProcedure;
        cmd.Parameters.Add(new SqlParameter("@Resource", resource));
        cmd.Parameters.Add(new SqlParameter("@LockMode", exclusive ? "Exclusive" : "Shared"));
        cmd.Parameters.Add(new SqlParameter("@LockOwner", "Transaction"));
        cmd.Parameters.Add(new SqlParameter("@LockTimeout", LockTimeoutMs));
        var result = new SqlParameter("@Result", SqlDbType.Int) { Direction = ParameterDirection.ReturnValue };
        cmd.Parameters.Add(result);
        await cmd.ExecuteNonQueryAsync(cancellationToken);

        if ((int)result.Value < 0)
        {
            throw new BusinessRuleException(Error.Conflict(
                "system.busy",
                "النظام مشغول بعملية أخرى على نفس البيانات، حاول مرة ثانية"));
        }
    }

    private void ClearTransaction(DbTransaction tx)
    {
        if (ReferenceEquals(CurrentTransaction, tx))
        {
            CurrentTransaction = null;
        }
    }

    public void Dispose()
    {
        if (CurrentTransaction is { } tx)
        {
            CurrentTransaction = null;
            tx.Dispose();
        }

        if (_connection is not null)
        {
            _connection.Dispose();
            _connection = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (CurrentTransaction is { } tx)
        {
            CurrentTransaction = null;
            await tx.DisposeAsync();
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
        }
    }

    private sealed class SharedTransactionHandle(SharedSqlSession session, DbTransaction tx) : ISharedTransaction
    {
        private bool _completed;

        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            if (_completed)
            {
                return;
            }

            await tx.CommitAsync(cancellationToken);
            _completed = true;
            session.ClearTransaction(tx);
        }

        public async Task RollbackAsync(CancellationToken cancellationToken)
        {
            if (_completed)
            {
                return;
            }

            await tx.RollbackAsync(cancellationToken);
            _completed = true;
            session.ClearTransaction(tx);
        }

        public async ValueTask DisposeAsync()
        {
            if (!_completed)
            {
                try
                {
                    await tx.RollbackAsync();
                }
                catch
                {
                    // Connection may already be closed/broken.
                }

                _completed = true;
                session.ClearTransaction(tx);
            }

            await tx.DisposeAsync();
        }
    }
}
