using System.IO;
using System.Text.Json;
using bams.desktop.Utils;

namespace bams.desktop.Services;

/// <summary>
/// Remembers, per username, until when the server locked login, so the lock survives an app restart.
/// This is a convenience only: the server remains the authority and rejects attempts while locked.
/// </summary>
public interface ILoginLockStore
{
    /// <summary>Returns the lock end time for the username, or null when it has no active lock.</summary>
    DateTime? GetLockEndUtc(string username);

    /// <summary>Remembers that the username is locked until the given time.</summary>
    void SaveLock(string username, DateTime lockEndsAtUtc);

    /// <summary>Forgets any remembered lock for the username.</summary>
    void ClearLock(string username);
}

/// <summary>File-backed <see cref="ILoginLockStore"/> stored under the user's local application data.</summary>
public sealed class LoginLockStore : ILoginLockStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BAMS",
        "login-locks.json");

    private readonly object _sync = new();

    public DateTime? GetLockEndUtc(string username)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return null;
        }

        lock (_sync)
        {
            var locks = ReadActiveLocks();
            return locks.TryGetValue(NormalizeUsername(username), out var endsAtUtc) ? endsAtUtc : null;
        }
    }

    public void SaveLock(string username, DateTime lockEndsAtUtc)
    {
        lock (_sync)
        {
            var locks = ReadActiveLocks();
            locks[NormalizeUsername(username)] = lockEndsAtUtc;
            WriteLocks(locks);
        }
    }

    public void ClearLock(string username)
    {
        lock (_sync)
        {
            var locks = ReadActiveLocks();
            if (locks.Remove(NormalizeUsername(username)))
            {
                WriteLocks(locks);
            }
        }
    }

    // Usernames are compared case-insensitively so "Alice" and "alice" share one lock entry.
    private static string NormalizeUsername(string username) => username.Trim().ToUpperInvariant();

    // Reads the file and drops expired entries; a missing or corrupt file means no locks.
    private static Dictionary<string, DateTime> ReadActiveLocks()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new Dictionary<string, DateTime>();
            }

            var stored = JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(FilePath));
            var now = DateTime.UtcNow;
            return stored?.Where(pair => pair.Value > now).ToDictionary(pair => pair.Key, pair => pair.Value)
                   ?? new Dictionary<string, DateTime>();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.WriteError("Could not read the stored login locks.", exception);
            return new Dictionary<string, DateTime>();
        }
    }

    // Persistence failure is logged and ignored; the server still enforces the lock.
    private static void WriteLocks(Dictionary<string, DateTime> locks)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(locks));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLog.WriteError("Could not save the login lock.", exception);
        }
    }
}
