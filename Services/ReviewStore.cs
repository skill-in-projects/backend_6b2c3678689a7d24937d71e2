using Backend.Models;
using Npgsql;

namespace Backend.Services;

// Saves the owners' reviews of the sitter and reads them back, newest first.
// The table is created the first time it is needed.
public class ReviewStore
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _tableLock = new(1, 1);
    private bool _tableReady;

    public ReviewStore(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Database connection string not found");
    }

    public async Task<SitterReview> AddAsync(string ownerName, int rating, string comment)
    {
        await using var conn = await OpenAsync();
        const string sql = """
            INSERT INTO public.sitter_reviews (owner_name, rating, comment)
            VALUES (@owner, @rating, @comment)
            RETURNING id, owner_name, rating, comment, created_at;
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("owner", ownerName);
        cmd.Parameters.AddWithValue("rating", rating);
        cmd.Parameters.AddWithValue("comment", comment);

        await using var reader = await cmd.ExecuteReaderAsync();
        await reader.ReadAsync();
        return Read(reader);
    }

    public async Task<List<SitterReview>> ListAsync()
    {
        await using var conn = await OpenAsync();
        const string sql = """
            SELECT id, owner_name, rating, comment, created_at
            FROM public.sitter_reviews
            ORDER BY id DESC
            LIMIT 100;
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        var reviews = new List<SitterReview>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            reviews.Add(Read(reader));
        }
        return reviews;
    }

    // Deletes one review. Returns false when no review has that number.
    public async Task<bool> DeleteAsync(int id)
    {
        await using var conn = await OpenAsync();
        const string sql = "DELETE FROM public.sitter_reviews WHERE id = @id;";
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("id", id);
        return await cmd.ExecuteNonQueryAsync() > 0;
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
                CREATE TABLE IF NOT EXISTS public.sitter_reviews (
                    id SERIAL PRIMARY KEY,
                    owner_name TEXT NOT NULL,
                    rating INTEGER NOT NULL CHECK (rating BETWEEN 1 AND 5),
                    comment TEXT NOT NULL DEFAULT '',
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

    private static SitterReview Read(NpgsqlDataReader reader) => new()
    {
        Id = reader.GetInt32(0),
        OwnerName = reader.GetString(1),
        Rating = reader.GetInt32(2),
        Comment = reader.GetString(3),
        CreatedAt = reader.GetDateTime(4),
    };
}
