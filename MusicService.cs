using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.VoiceNext;
using System.Diagnostics;
using System.IO;

namespace CelestineNeko
{
    public class MusicService
    {
        private readonly DiscordClient _client;
        private VoiceNextConnection? _voiceConnection;
        private Process? _ffmpegProcess;
        private Stream? _pcmStream;
        private bool _isPlaying = false;

        public MusicService(DiscordClient client)
        {
            _client = client;
        }

        public bool IsConnected => _voiceConnection != null;

        public bool IsPlaying => _isPlaying && _voiceConnection?.IsPlaying == true;

        public async Task<bool> JoinVoiceChannel(DiscordChannel channel)
        {
            try
            {
                if (channel?.Type != ChannelType.Voice)
                {
                    Console.WriteLine("错误：目标频道不是语音频道。");
                    return false;
                }

                var vnext = _client.GetVoiceNext();
                if (vnext == null)
                {
                    Console.WriteLine("VoiceNext 扩展未启用");
                    return false;
                }

                if (_voiceConnection != null)
                {
                    var currentChannel = _voiceConnection.TargetChannel;
                    if (currentChannel == channel)
                    {
                        Console.WriteLine("已经连接到目标语音频道");
                        return true;
                    }
                    else
                    {
                        Console.WriteLine("正在移动到新的语音频道...");
                        _voiceConnection.Dispose();
                        _voiceConnection = null;
                    }
                }

                Console.WriteLine($"尝试连接到语音频道: {channel.Name} (ID: {channel.Id})");

                _voiceConnection = await vnext.ConnectAsync(channel);
                Console.WriteLine("成功加入语音频道");
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"加入语音频道失败: {ex.Message}");
                return false;
            }
        }

        public async Task PlayFromUrl(string url)
        {
            if (_voiceConnection == null || _voiceConnection.IsPlaying)
                throw new InvalidOperationException("机器人未连接至语音频道");

            if (_isPlaying)
            {
                StopPlayback();
                await Task.Delay(500);
            }

            try
            {
                _isPlaying = true;

                string ffmpegArgs;
                bool isYouTube = url.Contains("youtube.com") || url.Contains("youtu.be");

                if (isYouTube)
                {
                    var audioUrl = await GetYouTubeAudioUrl(url);
                    ffmpegArgs = $@"-i ""{audioUrl}"" -ac 2 -f s16le -ar 48000 -af volume=0.5 pipe:1 -loglevel quiet";
                }
                else
                {
                    ffmpegArgs = $@"-i ""{url}"" -ac 2 -f s16le -ar 48000 -af volume=0.5 pipe:1 -loglevel quiet";
                }

                Console.WriteLine($"执行 FFmpeg 命令: ffmpeg {ffmpegArgs}");

                var ffmpeg = Process.Start(new ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = ffmpegArgs,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                });

                _ffmpegProcess = ffmpeg;

                _ = Task.Run(async () =>
                {
                    if (ffmpeg?.StandardError != null)
                    {
                        var error = await ffmpeg.StandardError.ReadToEndAsync();
                        if (!string.IsNullOrEmpty(error) && !error.Contains("pipe:1"))
                        {
                            Console.WriteLine($"FFmpeg 错误输出: {error}");
                        }
                    }
                });
       
                if (ffmpeg?.StandardOutput != null)
                {
                    _pcmStream = ffmpeg.StandardOutput.BaseStream;
                }
                else
                {
                    throw new InvalidOperationException("FFmpeg 进程或其输出流未正确初始化。");
                }

                var transmit = _voiceConnection.GetTransmitSink();

                await _pcmStream.CopyToAsync(transmit);
                await ffmpeg.WaitForExitAsync();

                if (ffmpeg.ExitCode != 0)
                {
                    throw new Exception($"FFmpeg 进程退出代码: {ffmpeg.ExitCode}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"播放失败: {ex.Message}");
                throw;
            }
            finally
            {
                _isPlaying = false;
            }
        }

        private async Task<string> GetYouTubeAudioUrl(string youtubeUrl)
        {
            try
            {
                var process = Process.Start(new ProcessStartInfo
                {
                    FileName = "yt-dlp",
                    Arguments = $@"-g -f ""bestaudio[ext=m4a]/bestaudio"" --no-playlist ""{youtubeUrl}""",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                });

                if (process == null)
                {
                    throw new Exception("无法启动 yt-dlp 进程");
                }

                var audioUrl = await process.StandardOutput.ReadToEndAsync();
                var error = await process.StandardError.ReadToEndAsync();

                await process.WaitForExitAsync();

                if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(audioUrl))
                {
                    throw new Exception($"yt-dlp 失败: {error}");
                }

                return audioUrl.Trim();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"获取 YouTube 音频流失败: {ex.Message}");
                throw new Exception($"无法获取 YouTube 音频流: {ex.Message}");
            }
        }

        public void StopPlayback()
        {
            try
            {
                _ffmpegProcess?.Kill();
                _pcmStream?.Close();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"停止播放时出错: {ex.Message}");
            }
            finally
            {
                _ffmpegProcess = null;
                _pcmStream = null;
                _isPlaying = false;
            }
        }

        public async Task LeaveVoiceChannel()
        {
            StopPlayback();
            if (_voiceConnection != null && !_voiceConnection.IsPlaying)
            {
                _voiceConnection.Dispose();
                _voiceConnection = null;
            }
            await Task.CompletedTask;
        }
        public DiscordChannel? GetCurrentChannel()
        {
            return _voiceConnection?.TargetChannel;
        }

        public async Task PlayYouTube(string url)
        {
            await PlayFromUrl(url);
        }
    }
}