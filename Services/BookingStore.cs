using Backend.Models;
using Npgsql;

namespace Backend.Services;

// Saves and reads bookings. The table is created the first time it is needed.
public class BookingStore
{
    private const string Columns = "id, owner_name, cat_name, visit_at, notes, status, created_at";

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
            INSERT INTO public.bookings (owner_name, cat_name, visit_at, notes, status)
            VALUES (@owner, @cat, @visit, @notes, 'Waiting')
            RETURNING id, owner_name, cat_name, visit_at, notes, status, created_at;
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
        var sql = $"SELECT {Columns} FROM public.bookings {filter}ORDER BY created_at DESC LIMIT 100;";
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

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var conn = new NpgsqlConnection(_connectionString);
        try
        {
            await conn.OpenAsync();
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
                CREATE TABLE IF NOT EXISTS public.bookings (
                    id SERIAL PRIMARY KEY,
                    owner_name TEXT NOT NULL,
                    cat_name TEXT NOT NULL,
                    visit_at TIMESTAMP NOT NULL,
                    notes TEXT NOT NULL DEFAULT '',
                    status TEXT NOT NULL DEFAULT 'Waiting',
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

    private static Booking Read(NpgsqlDataReader reader) => new()
    {
        Id = reader.GetInt32(0),
        OwnerName = reader.GetString(1),
        CatName = reader.GetString(2),
        VisitAt = reader.GetDateTime(3),
        Notes = reader.GetString(4),
        Status = reader.GetString(5),
        CreatedAt = reader.GetDateTime(6),
    };
}
