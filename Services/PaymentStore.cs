using Backend.Models;
using Npgsql;

namespace Backend.Services;

// The payment queue. A worker takes a job with a 30 second lease: while the lease runs, other workers skip it.
// If the job is not marked done before the lease ends, it comes back in line.
// The tables are created the first time they are needed.
public class PaymentStore
{
    public const int LeaseSeconds = 30;
    public const int VisitFeeCents = 12000;

    private const string Columns = "id, booking_id, owner_name, amount_cents, status, attempts, result_note, lease_until, created_at";

    private readonly string _connectionString;
    private readonly SemaphoreSlim _tableLock = new(1, 1);
    private bool _tableReady;

    public PaymentStore(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Database connection string not found");
    }

    // One payment job per booking. A second request for the same booking does nothing.
    public async Task EnqueueAsync(int bookingId, string ownerName)
    {
        await using var conn = await OpenAsync();
        const string sql = """
            INSERT INTO public.payment_jobs (booking_id, owner_name, amount_cents, status)
            VALUES (@booking, @owner, @amount, 'waiting')
            ON CONFLICT (booking_id) DO NOTHING;
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("booking", bookingId);
        cmd.Parameters.AddWithValue("owner", ownerName);
        cmd.Parameters.AddWithValue("amount", VisitFeeCents);
        await cmd.ExecuteNonQueryAsync();
    }

    // Takes the oldest job that is waiting, or whose lease has run out. Returns null when there is none.
    public async Task<PaymentJob?> ClaimNextAsync()
    {
        await using var conn = await OpenAsync();
        var sql = $"""
            UPDATE public.payment_jobs
            SET status = 'in_progress', attempts = attempts + 1,
                lease_until = NOW() + INTERVAL '{LeaseSeconds} seconds', updated_at = NOW()
            WHERE id = (
                SELECT id FROM public.payment_jobs
                WHERE status = 'waiting' OR (status = 'in_progress' AND lease_until < NOW())
                ORDER BY id
                LIMIT 1
                FOR UPDATE SKIP LOCKED
            )
            RETURNING {Columns};
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? Read(reader) : null;
    }

    public async Task MarkDoneAsync(int id, string resultNote)
    {
        await using var conn = await OpenAsync();
        const string sql = """
            UPDATE public.payment_jobs SET status = 'done', lease_until = NULL, result_note = @note, updated_at = NOW()
            WHERE id = @id;
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("note", resultNote);
        cmd.Parameters.AddWithValue("id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    // The worker gave up on this job. It stays out of the queue until a person sends it back.
    public async Task GiveUpAsync(int bookingId, string resultNote)
    {
        await using var conn = await OpenAsync();
        const string sql = """
            UPDATE public.payment_jobs SET status = 'failed', lease_until = NULL, result_note = @note, updated_at = NOW()
            WHERE booking_id = @booking;
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("note", resultNote);
        cmd.Parameters.AddWithValue("booking", bookingId);
        await cmd.ExecuteNonQueryAsync();
    }

    // Puts a job that gave up back in line, with its tries counted again.
    public async Task ReopenAsync(int bookingId)
    {
        await using var conn = await OpenAsync();
        const string sql = """
            UPDATE public.payment_jobs SET status = 'waiting', attempts = 0, lease_until = NULL, result_note = '', updated_at = NOW()
            WHERE booking_id = @booking;
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("booking", bookingId);
        await cmd.ExecuteNonQueryAsync();
    }

    // Writes a note but keeps the lease running, so the job waits for it to end.
    public async Task NoteAsync(int id, string resultNote)
    {
        await using var conn = await OpenAsync();
        const string sql = """
            UPDATE public.payment_jobs SET result_note = @note, updated_at = NOW()
            WHERE id = @id;
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("note", resultNote);
        cmd.Parameters.AddWithValue("id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<PaymentJob>> ListJobsAsync()
    {
        await using var conn = await OpenAsync();
        var sql = $"SELECT {Columns} FROM public.payment_jobs ORDER BY id DESC LIMIT 100;";
        await using var cmd = new NpgsqlCommand(sql, conn);
        var jobs = new List<PaymentJob>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            jobs.Add(Read(reader));
        }
        return jobs;
    }

    public async Task<List<LedgerEntry>> LedgerAsync()
    {
        await using var conn = await OpenAsync();
        const string sql = """
            SELECT charge_key, booking_id, owner_name, amount_cents, created_at
            FROM public.stand_in_payment_ledger ORDER BY created_at DESC LIMIT 100;
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        var entries = new List<LedgerEntry>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            entries.Add(new LedgerEntry
            {
                ChargeKey = reader.GetString(0),
                BookingId = reader.GetInt32(1),
                OwnerName = reader.GetString(2),
                AmountCents = reader.GetInt32(3),
                CreatedAt = reader.GetDateTime(4),
            });
        }
        return entries;
    }

    // Totals for the operator view: what is owed by every job, and what the provider has captured.
    public async Task<(long Owed, long Captured)> TotalsAsync()
    {
        await using var conn = await OpenAsync();
        const string sql = """
            SELECT
                (SELECT COALESCE(SUM(amount_cents), 0) FROM public.payment_jobs),
                (SELECT COALESCE(SUM(amount_cents), 0) FROM public.stand_in_payment_ledger);
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        await reader.ReadAsync();
        return (reader.GetInt64(0), reader.GetInt64(1));
    }

    public async Task<NpgsqlConnection> OpenAsync()
    {
        var conn = new NpgsqlConnection(_connectionString);
        try
        {
            await conn.OpenAsync();
            await EnsureTablesAsync(conn);
            return conn;
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
    }

    private async Task EnsureTablesAsync(NpgsqlConnection conn)
    {
        if (_tableReady) return;

        await _tableLock.WaitAsync();
        try
        {
            if (_tableReady) return;

            const string sql = """
                CREATE TABLE IF NOT EXISTS public.payment_jobs (
                    id SERIAL PRIMARY KEY,
                    booking_id INTEGER NOT NULL UNIQUE,
                    owner_name TEXT NOT NULL,
                    amount_cents INTEGER NOT NULL,
                    status TEXT NOT NULL DEFAULT 'waiting',
                    attempts INTEGER NOT NULL DEFAULT 0,
                    result_note TEXT NOT NULL DEFAULT '',
                    lease_until TIMESTAMPTZ NULL,
                    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
                );
                CREATE INDEX IF NOT EXISTS payment_jobs_status_idx ON public.payment_jobs (status, id);
                CREATE TABLE IF NOT EXISTS public.stand_in_payment_ledger (
                    charge_key TEXT PRIMARY KEY,
                    booking_id INTEGER NOT NULL,
                    owner_name TEXT NOT NULL,
                    amount_cents INTEGER NOT NULL,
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

    private static PaymentJob Read(NpgsqlDataReader reader) => new()
    {
        Id = reader.GetInt32(0),
        BookingId = reader.GetInt32(1),
        OwnerName = reader.GetString(2),
        AmountCents = reader.GetInt32(3),
        Status = reader.GetString(4),
        Attempts = reader.GetInt32(5),
        ResultNote = reader.GetString(6),
        LeaseUntil = reader.IsDBNull(7) ? null : reader.GetDateTime(7),
        CreatedAt = reader.GetDateTime(8),
    };
}
