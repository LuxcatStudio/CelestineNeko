using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.VoiceNext;
using System.Diagnostics;

namespace CelestineNeko;

public sealed class MusicService(DiscordClient client)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile VoiceNextConnection? _connection;
    private CancellationTokenSource? _stop;
    private volatile Task _playback = Task.CompletedTask;

    public bool IsConnected => _connection is not null;
    public bool IsPlaying => !_playback.IsCompleted;
    public DiscordChannel? GetCurrentChannel() => _connection?.TargetChannel;

    public async Task<bool> JoinVoiceChannel(DiscordChannel channel)
    {
        if (channel.Type != ChannelType.Voice) return false;
        await _gate.WaitAsync();
        try
        {
            if (_connection?.TargetChannel.Id == channel.Id) return true;
            await DisconnectAsync();
            _connection = await client.GetVoiceNext().ConnectAsync(channel);
            return true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"加入语音频道失败: {ex.Message}");
            return false;
        }
        finally { _gate.Release(); }
    }

    public static bool IsAudioUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" &&
        uri.IsWellFormedOriginalString() && uri.UserInfo.Length == 0 && !uri.IsLoopback;

    public async Task PlayFromUrl(string url)
    {
        if (!IsAudioUrl(url)) throw new InvalidOperationException("无效的音频链接。");
        Task playback;
        await _gate.WaitAsync();
        try
        {
            var connection = _connection ?? throw new InvalidOperationException("机器人未连接至语音频道。");
            if (IsPlaying) throw new InvalidOperationException("已有音频在播放，请先停止。");
            _stop?.Dispose();
            _stop = new CancellationTokenSource();
            playback = _playback = StreamAsync(connection, new Uri(url), _stop.Token);
        }
        finally { _gate.Release(); }
        // Do not hold the gate during playback: stop/leave must be able to cancel it.
        await playback;
    }

    private static async Task StreamAsync(VoiceNextConnection connection, Uri source, CancellationToken token)
    {
        var host = source.IdnHost;
        var url = host is "youtube.com" or "youtu.be" || host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase)
            ? await ResolveYouTubeAsync(source.AbsoluteUri, token) : source.AbsoluteUri;
        token.ThrowIfCancellationRequested();
        using var ffmpeg = Start("ffmpeg", "-nostdin", "-loglevel", "quiet", "-protocol_whitelist",
            "http,https,tcp,tls,crypto", "-rw_timeout", "30000000", "-i", url, "-vn", "-ac", "2",
            "-f", "s16le", "-ar", "48000", "-af", "volume=0.5", "pipe:1");
        try
        {
            var sink = connection.GetTransmitSink();
            await ffmpeg.StandardOutput.BaseStream.CopyToAsync(sink, 81920, token);
            await ffmpeg.WaitForExitAsync(token);
            if (ffmpeg.ExitCode != 0) throw new InvalidOperationException("FFmpeg 无法播放该音频。");
            await sink.FlushAsync(token);
            await connection.WaitForPlaybackFinishAsync().WaitAsync(token);
        }
        finally { KillIfRunning(ffmpeg); }
    }

    private static async Task<string> ResolveYouTubeAsync(string url, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        using var process = Start("yt-dlp", "--ignore-config", "--no-playlist", "-g", "-f", "bestaudio[ext=m4a]/bestaudio", "--", url);
        try
        {
            var audio = (await process.StandardOutput.ReadToEndAsync(deadline.Token)).Trim();
            await process.WaitForExitAsync(deadline.Token);
            if (process.ExitCode != 0 || !IsAudioUrl(audio))
                throw new InvalidOperationException("yt-dlp 无法获取音频流。");
            return audio;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new InvalidOperationException("yt-dlp 获取音频超时。");
        }
        finally { KillIfRunning(process); }
    }

    private static Process Start(string executable, params string[] args)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.Environment.Remove("DISCORD_TOKEN");
        foreach (var arg in args) start.ArgumentList.Add(arg);
        var process = Process.Start(start) ?? throw new InvalidOperationException($"无法启动 {executable}");
        // Drain diagnostics without buffering an entire stream or logging signed URLs.
        process.BeginErrorReadLine();
        return process;
    }

    private static void KillIfRunning(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { /* Process exited concurrently. */ }
    }

    public async Task StopPlaybackAsync()
    {
        await _gate.WaitAsync();
        try { await StopCoreAsync(); }
        finally { _gate.Release(); }
    }

    private async Task StopCoreAsync()
    {
        _stop?.Cancel();
        // PlayFromUrl owns reporting the original playback error.
        await _playback.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _stop?.Dispose();
        _stop = null;
        _playback = Task.CompletedTask;
    }

    public async Task LeaveVoiceChannel()
    {
        await _gate.WaitAsync();
        try { await DisconnectAsync(); }
        finally { _gate.Release(); }
    }

    private async Task DisconnectAsync()
    {
        await StopCoreAsync();
        var connection = _connection;
        _connection = null;
        connection?.Dispose();
    }
}
