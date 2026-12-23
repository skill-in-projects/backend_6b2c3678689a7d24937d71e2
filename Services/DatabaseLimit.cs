namespace Backend.Services;

// Spots the database's monthly limit error, so every endpoint can answer the same calm way.
public static class DatabaseLimit
{
    public static bool IsExceeded(Exception ex)
    {
        for (var current = ex; current != null; current = current.InnerException)
        {
            var message = current.Message;
            if (message.Contains("exceeded", StringComparison.OrdinalIgnoreCase) &&
                message.Contains("quota", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}
