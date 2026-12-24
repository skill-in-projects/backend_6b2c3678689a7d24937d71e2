using Backend.Models;
using Npgsql;

namespace Backend.Services;

// Saves booking jobs, hands them to the worker one at a time, and reads them back.
// The tables are created the first time they are needed.
public class BookingStore
{
    private const string Columns = "id, owner_name, cat_name, visit_at, notes, status, result_note, created_at, attempts";

    private readonly string _connectionString;
    private readonly SemaphoreSlim _tableLock = new(1, 1);
    private bool _tableReady;

    public BookingStore(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Database connection string not found");
    }

    public async Task<Booking> AddAsync(string ownerName, string catName, DateTime visitAt, string notes)
    {
        await using var conn = await OpenAsync();
        const string sql = """
            INSERT INTO public.booking_jobs (owner_name, cat_name, visit_at, notes, status)
            VALUES (@owner, @cat, @visit, @notes, 'waiting')
            RETURNING id, owner_name, cat_name, visit_at, notes, status, result_note, created_at, attempts;
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("owner", ownerName);
        cmd.Parameters.AddWithValue("cat", catName);
        cmd.Parameters.AddWithValue("visit", visitAt);
        cmd.Parameters.AddWithValue("notes", notes);

        await using var reader = await cmd.ExecuteReaderAsync();
        await reader.ReadAsync();
        return Read(reader);
    }

    public async Task<List<Booking>> ListAsync(string? ownerName)
    {
        await using var conn = await OpenAsync();
        var filter = ownerName is null ? "" : "WHERE owner_name = @owner ";
        var sql = $"SELECT {Columns} FROM public.booking_jobs {filter}ORDER BY id DESC LIMIT 100;";
        await using var cmd = new NpgsqlCommand(sql, conn);
        if (ownerName is not null)
        {
            cmd.Parameters.AddWithValue("owner", ownerName);
        }

        var bookings = new List<Booking>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            bookings.Add(Read(reader));
        }
        return bookings;
    }

    // Takes the oldest waiting job and marks it in progress. Returns null when the queue is empty.
    public async Task<Booking?> ClaimNextWaitingAsync()
    {
        await using var conn = await OpenAsync();
        var sql = $"""
            UPDATE public.booking_jobs SET status = 'in_progress', updated_at = NOW()
            WHERE id = (
                SELECT id FROM public.booking_jobs
                WHERE status = 'waiting'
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

    // Saves the job's status, how many tries it has had so far, and a note for the owner.
    public async Task UpdateStatusAsync(int id, string status, int attempts, string resultNote)
    {
        await using var conn = await OpenAsync();
        const string sql = """
            UPDATE public.booking_jobs SET status = @status, attempts = @attempts, result_note = @note, updated_at = NOW()
            WHERE id = @id;
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("status", status);
        cmd.Parameters.AddWithValue("attempts", attempts);
        cmd.Parameters.AddWithValue("note", resultNote);
        cmd.Parameters.AddWithValue("id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    // Puts a booking that gave up back in line, with its tries counted again.
    public async Task ReopenAsync(int id)
    {
        await using var conn = await OpenAsync();
        const string sql = """
            UPDATE public.booking_jobs SET status = 'waiting', attempts = 0, result_note = '', updated_at = NOW()
            WHERE id = @id;
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    // The stand-in calendar keeps one job per visit time. Returns false when that time is already taken.
    public async Task<bool> ReserveSlotAsync(int jobId, DateTime visitAt)
    {
        await using var conn = await OpenAsync();
        const string sql = """
            INSERT INTO public.stand_in_calendar_slots (visit_at, job_id)
            VALUES (@visit, @job)
            ON CONFLICT (visit_at) DO NOTHING;
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("visit", visitAt);
        cmd.Parameters.AddWithValue("job", jobId);
        return await cmd.ExecuteNonQueryAsync() == 1;
    }

    private async Task<NpgsqlConnection> OpenAsync()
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
                CREATE TABLE IF NOT EXISTS public.booking_jobs (
                    id SERIAL PRIMARY KEY,
                    owner_name TEXT NOT NULL,
                    cat_name TEXT NOT NULL,
                    visit_at TIMESTAMP NOT NULL,
                    notes TEXT NOT NULL DEFAULT '',
                    status TEXT NOT NULL DEFAULT 'waiting',
                    result_note TEXT NOT NULL DEFAULT '',
                    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
                );
                ALTER TABLE public.booking_jobs ADD COLUMN IF NOT EXISTS attempts INTEGER NOT NULL DEFAULT 0;
                CREATE INDEX IF NOT EXISTS booking_jobs_status_idx ON public.booking_jobs (status, id);
                CREATE TABLE IF NOT EXISTS public.stand_in_calendar_slots (
                    visit_at TIMESTAMP PRIMARY KEY,
                    job_id INTEGER NOT NULL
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

    private static Booking Read(NpgsqlDataReader reader) => new()
    {
        Id = reader.GetInt32(0),
        OwnerName = reader.GetString(1),
        CatName = reader.GetString(2),
        VisitAt = reader.GetDateTime(3),
        Notes = reader.GetString(4),
        Status = reader.GetString(5),
        ResultNote = reader.GetString(6),
        CreatedAt = reader.GetDateTime(7),
        Attempts = reader.GetInt32(8),
    };
}
