using System.Data;
using System.Data.Common;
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
