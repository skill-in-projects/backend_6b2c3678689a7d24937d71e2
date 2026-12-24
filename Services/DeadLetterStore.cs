using Backend.Models;
using Npgsql;

namespace Backend.Services;

// The jobs the worker gave up on, kept so a person can look at each one and decide.
// The table is created the first time it is needed.
public class DeadLetterStore
{
    private const string Columns = """
        d.id, d.kind, d.source_id, d.owner_name, d.attempts, d.last_answer, d.status, d.created_at,
        COALESCE((SELECT SUM(l.amount_cents) FROM public.stand_in_payment_ledger l WHERE l.booking_id = d.source_id), 0)
        """;

    private readonly PaymentStore _payments;
    private readonly SemaphoreSlim _tableLock = new(1, 1);
    private bool _tableReady;

    public DeadLetterStore(PaymentStore payments)
    {
        _payments = payments;
    }

    public async Task AddAsync(string kind, int sourceId, string ownerName, int attempts, string lastAnswer)
    {
        await using var conn = await OpenAsync();
        const string sql = """
            INSERT INTO public.dead_letter_jobs (kind, source_id, owner_name, attempts, last_answer)
            VALUES (@kind, @source, @owner, @attempts, @answer);
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("kind", kind);
        cmd.Parameters.AddWithValue("source", sourceId);
        cmd.Parameters.AddWithValue("owner", ownerName);
        cmd.Parameters.AddWithValue("attempts", attempts);
        cmd.Parameters.AddWithValue("answer", lastAnswer);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<DeadLetterJob>> ListAsync()
    {
        await using var conn = await OpenAsync();
        var sql = $"SELECT {Columns} FROM public.dead_letter_jobs d ORDER BY d.id DESC LIMIT 100;";
        await using var cmd = new NpgsqlCommand(sql, conn);
        var jobs = new List<DeadLetterJob>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            jobs.Add(Read(reader));
        }
        return jobs;
    }

    public async Task<DeadLetterJob?> GetAsync(int id)
    {
        await using var conn = await OpenAsync();
        var sql = $"SELECT {Columns} FROM public.dead_letter_jobs d WHERE d.id = @id;";
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("id", id);
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? Read(reader) : null;
    }

    public async Task SetStatusAsync(int id, string status)
    {
        await using var conn = await OpenAsync();
        const string sql = "UPDATE public.dead_letter_jobs SET status = @status WHERE id = @id;";
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("status", status);
        cmd.Parameters.AddWithValue("id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    // The payment store's connection also makes sure the payment ledger exists, which the captured money reads from.
    private async Task<NpgsqlConnection> OpenAsync()
    {
        var conn = await _payments.OpenAsync();
        try
        {
            await EnsureTableAsync(conn);
            return conn;
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
    }

    private async Task EnsureTableAsync(NpgsqlConnection conn)
    {
        if (_tableReady) return;

        await _tableLock.WaitAsync();
        try
        {
            if (_tableReady) return;

            const string sql = """
                CREATE TABLE IF NOT EXISTS public.dead_letter_jobs (
                    id SERIAL PRIMARY KEY,
                    kind TEXT NOT NULL,
                    source_id INTEGER NOT NULL,
                    owner_name TEXT NOT NULL,
                    attempts INTEGER NOT NULL,
                    last_answer TEXT NOT NULL DEFAULT '',
                    status TEXT NOT NULL DEFAULT 'open',
                    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
                );
                """;
            await using var cmd = new NpgsqlCommand(sql, conn);
            await cmd.ExecuteNonQueryAsync();
            _tableReady = true;
        }
        finally
        {
            _tableLock.Release();
        }
    }

    private static DeadLetterJob Read(NpgsqlDataReader reader) => new()
    {
        Id = reader.GetInt32(0),
        Kind = reader.GetString(1),
        SourceId = reader.GetInt32(2),
        OwnerName = reader.GetString(3),
        Attempts = reader.GetInt32(4),
        LastAnswer = reader.GetString(5),
        Status = reader.GetString(6),
        CreatedAt = reader.GetDateTime(7),
        CapturedCents = reader.GetInt64(8),
    };
}
