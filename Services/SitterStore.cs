using Backend.Models;
using Npgsql;

namespace Backend.Services;

// Reads the sitters that owners can look at.
// The table is created the first time it is needed, with five example sitters if it is empty.
public class SitterStore
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _tableLock = new(1, 1);
    private bool _tableReady;

    public SitterStore(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Database connection string not found");
    }

    // All sitters, or only those whose city contains the text (any case).
    public async Task<List<Sitter>> ListAsync(string? city)
    {
        var filter = !string.IsNullOrWhiteSpace(city);
        await using var conn = await OpenAsync();
        const string sql = """
            SELECT id, name, city, price_per_visit, bio
            FROM public.sitters
            WHERE @filter = FALSE OR city ILIKE @pattern
            ORDER BY name;
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("filter", filter);
        cmd.Parameters.AddWithValue("pattern", $"%{EscapeLike(city?.Trim() ?? "")}%");

        var sitters = new List<Sitter>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            sitters.Add(Read(reader));
        }
        return sitters;
    }

    // One sitter by number, or null when there is none.
    public async Task<Sitter?> GetAsync(int id)
    {
        await using var conn = await OpenAsync();
        const string sql = """
            SELECT id, name, city, price_per_visit, bio
            FROM public.sitters
            WHERE id = @id;
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("id", id);

        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? Read(reader) : null;
    }

    // Stops % and _ in the typed city from acting as wildcards.
    private static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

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

            const string createSql = """
                CREATE TABLE IF NOT EXISTS public.sitters (
                    id SERIAL PRIMARY KEY,
                    name TEXT NOT NULL,
                    city TEXT NOT NULL,
                    price_per_visit INTEGER NOT NULL CHECK (price_per_visit >= 0),
                    bio TEXT NOT NULL DEFAULT ''
                );
                """;
            await using (var create = new NpgsqlCommand(createSql, conn))
            {
                await create.ExecuteNonQueryAsync();
            }

            const string countSql = "SELECT COUNT(*) FROM public.sitters;";
            await using (var count = new NpgsqlCommand(countSql, conn))
            {
                var existing = (long)(await count.ExecuteScalarAsync() ?? 0L);
                if (existing == 0)
                {
                    const string seedSql = """
                        INSERT INTO public.sitters (name, city, price_per_visit, bio) VALUES
                            ('Mira Lind', 'Lisbon', 15, 'Visits twice a day, feeds on schedule and sends a photo after each visit.'),
                            ('Tomas Ruiz', 'Berlin', 20, 'Former vet nurse who is happy with shy cats and cats on medication.'),
                            ('Priya Nair', 'Austin', 18, 'Stays for longer visits when needed and keeps play time in every visit.'),
                            ('Hannah Berg', 'Leeds', 14, 'Quiet, patient visits, with a short note about the cat''s mood.'),
                            ('Kofi Mensah', 'Toronto', 22, 'Evening and weekend visits, with spare keys kept in a locked box.');
                        """;
                    await using var seed = new NpgsqlCommand(seedSql, conn);
                    await seed.ExecuteNonQueryAsync();
                }
            }

            _tableReady = true;
        }
        finally
        {
            _tableLock.Release();
        }
    }

    private static Sitter Read(NpgsqlDataReader reader) => new()
    {
        Id = reader.GetInt32(0),
        Name = reader.GetString(1),
        City = reader.GetString(2),
        PricePerVisit = reader.GetInt32(3),
        Bio = reader.GetString(4),
    };
}
