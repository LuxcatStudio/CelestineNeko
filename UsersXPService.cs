using LiteDB;

namespace CelestineNeko;

public class UsersXP
{
    [BsonId]
    public ulong UserId { get; set; }
    public int XP { get; set; }
    // Absent on existing records; first check-in preserves the old balance.
    public int? LastCheckInUtcDay { get; set; }
}

public sealed class UsersXPService : IDisposable
{
    private readonly LiteDatabase _db;
    private readonly ILiteCollection<UsersXP> _users;
    private readonly TimeProvider _clock;
    private readonly object _writeLock = new();

    public UsersXPService(string connectionString = "usersxp.db", TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _db = new LiteDatabase(connectionString);
        _users = _db.GetCollection<UsersXP>("usersxp");
        _users.EnsureIndex(x => x.XP);
    }

    public (bool Awarded, int XP) CheckIn(ulong userId)
    {
        // The bot owns one direct-mode database. Serialize read/modify/write across commands.
        lock (_writeLock)
        {
            int day = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime).DayNumber;
            var user = GetUser(userId) ?? new UsersXP { UserId = userId };
            if (user.LastCheckInUtcDay >= day)
                return (false, user.XP);

            user.XP = checked(user.XP + 10);
            user.LastCheckInUtcDay = day;
            _users.Upsert(user);
            return (true, user.XP);
        }
    }

    public void AddOrUpdateUser(ulong userId, int xpToAdd = 0) => UpdateXP(userId, xp => checked(xp + xpToAdd));
    public void SetUserXP(ulong userId, int xp) => UpdateXP(userId, _ => xp);

    private void UpdateXP(ulong userId, Func<int, int> update)
    {
        lock (_writeLock)
        {
            var user = GetUser(userId) ?? new UsersXP { UserId = userId };
            user.XP = update(user.XP);
            _users.Upsert(user);
        }
    }

    public UsersXP? GetUser(ulong userId) => _users.FindById(unchecked((long)userId));
    public int GetUserXP(ulong userId) => GetUser(userId)?.XP ?? 0;
    public int GetTotalUsers() => _users.Count();

    public List<UsersXP> GetLeaderboard(int limit = 10) =>
        _users.Query().OrderByDescending(x => x.XP).Limit(limit).ToList();

    public (int XP, int Rank) GetStanding(ulong userId)
    {
        var user = GetUser(userId);
        if (user is null) return (0, 0);
        // Competition ranking (1, 1, 3) without materializing the entire leaderboard.
        return (user.XP, 1 + _users.Count(Query.GT(nameof(UsersXP.XP), user.XP)));
    }

    public int GetUserRank(ulong userId) => GetStanding(userId).Rank;

    public bool DeleteUser(ulong userId)
    {
        lock (_writeLock) return _users.Delete(unchecked((long)userId));
    }

    public void Dispose() => _db.Dispose();
}
