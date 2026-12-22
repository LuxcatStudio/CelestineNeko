using DSharpPlus.CommandsNext;
using LiteDB;
using Xunit;

namespace CelestineNeko.Tests;

public sealed class BotTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory();
    private string Config => Path.Combine(_dir.FullName, "config.json");
    private string Database => Path.Combine(_dir.FullName, "usersxp.db");
    public void Dispose() => _dir.Delete(true);

    [Fact]
    public void ClientRegistersCommandsWithoutConnecting()
    {
        using var db = new UsersXPService(Database);
        using var client = Program.CreateClient(new BotConfig { Token = "offline-test" }, db);
        var commands = client.GetCommandsNext().RegisteredCommands;
        Assert.Contains("签到", commands.Keys);
        Assert.Contains("play", commands.Keys);
        Assert.Contains("leaderboard", commands.Keys);
    }

    [Fact]
    public void CheckInIsAtomicAndPersistsAcrossRestarts()
    {
        const ulong id = 1234567890123456789;
        var clock = new TestClock();
        using (var db = new UsersXPService(Database, clock))
        {
            int awarded = 0;
            Parallel.For(0, 32, _ =>
            {
                if (db.CheckIn(id).Awarded) Interlocked.Increment(ref awarded);
            });
            Assert.Equal(1, awarded);
            Assert.Equal(10, db.GetUserXP(id));
        }
        using var reopened = new UsersXPService(Database, clock);
        Assert.Equal((false, 10), reopened.CheckIn(id));
        clock.UtcNow = clock.UtcNow.AddMinutes(1);
        Assert.Equal((true, 20), reopened.CheckIn(id));
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset UtcNow = new(2026, 1, 1, 23, 59, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    [Fact]
    public void LegacyUsersKeepBalanceAndTiedScoresShareRank()
    {
        using (var old = new LiteDatabase(Database))
            old.GetCollection("usersxp").Insert(new BsonDocument { ["_id"] = 1L, ["XP"] = 40 });
        using var db = new UsersXPService(Database);
        Assert.Equal((true, 50), db.CheckIn(1));
        db.SetUserXP(2, 50);
        db.AddOrUpdateUser(3, 30);
        Assert.Equal((50, 1), db.GetStanding(1));
        Assert.Equal((50, 1), db.GetStanding(2));
        Assert.Equal((30, 3), db.GetStanding(3));
        Assert.Equal((0, 0), db.GetStanding(4));
        Assert.Equal(new[] { 50, 50 }, db.GetLeaderboard(2).Select(x => x.XP));
        Assert.True(db.DeleteUser(3));
        Assert.Equal(2, db.GetTotalUsers());
    }

    [Fact]
    public void ParallelUpdatesDoNotLosePoints()
    {
        using var db = new UsersXPService(Database);
        Parallel.For(0, 50, _ => db.AddOrUpdateUser(1, 1));
        Assert.Equal(50, db.GetUserXP(1));
    }

    [Fact]
    public void TokenOverrideWorksWithOrWithoutConfig()
    {
        Assert.Equal("!", Assert.Single(BotConfig.Load(Config, "test").Prefix));
        File.WriteAllText(Config, """{"discord":{"Token":"local","prefix":["?","?"]}}""");
        Assert.Equal("local", BotConfig.Load(Config, null).Token);
        var config = BotConfig.Load(Config, "override");
        Assert.Equal("override", config.Token);
        Assert.Equal("?", Assert.Single(config.Prefix));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"Discord":{"token":"你的bot_token_在这里"}}""")]
    [InlineData("""{"Discord":{"token":"test","Prefix":[" "]}}""")]
    [InlineData("""{"Discord":{"token":"test","Prefix":[]}}""")]
    public void InvalidConfigFailsBeforeConnecting(string json)
    {
        File.WriteAllText(Config, json);
        Assert.Throws<InvalidDataException>(() => BotConfig.Load(Config, null));
    }

    [Theory]
    [InlineData("file:///tmp/audio.mp3", false)]
    [InlineData("ftp://example.org/track", false)]
    [InlineData("http://localhost/track", false)]
    [InlineData("https://example.org/track?id=42&name=a%20b", true)]
    public void AudioUrlValidation(string url, bool expected) => Assert.Equal(expected, MusicService.IsAudioUrl(url));
}
