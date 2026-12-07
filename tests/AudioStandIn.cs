using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using SDL2;

internal static class AudioStandIn
{
    private const int SampleRate = 44100;

    private static void Main(string[] args)
    {
        Require(args.Length == 2 && args[1] == "-window" && (args[0] == "dummy" || args[0] == "disk"),
            "unexpected forwarded arguments");
        Require(Environment.GetEnvironmentVariable("SDL_AUDIODRIVER") == args[0], "unexpected audio driver setting");
        Require(SDL.SDL_Init(SDL.SDL_INIT_AUDIO) == 0, SDL.SDL_GetError());
        try
        {
            string driver = SDL.SDL_GetCurrentAudioDriver();
            Require(driver == args[0], "SDL selected " + driver);
            PlayFixture();
            Console.WriteLine("SDL " + driver + " mixer opened, played music and an effect, and finished both.");
        }
        finally { SDL.SDL_Quit(); }
    }

    private static void PlayFixture()
    {
        const string tone = "tone.wav";
        WriteTone(tone);
        Require(SDL_mixer.Mix_OpenAudio(SampleRate, SDL.AUDIO_S16SYS, 2, 1024) == 0, SDL.SDL_GetError());
        IntPtr music = IntPtr.Zero, sound = IntPtr.Zero;
        using (var finished = new ManualResetEvent(false))
        {
            SDL_mixer.MusicFinishedDelegate completed = () => finished.Set();
            try
            {
                int rate, channels;
                ushort format;
                Require(SDL_mixer.Mix_QuerySpec(out rate, out format, out channels) > 0 &&
                    rate == SampleRate && format == SDL.AUDIO_S16SYS && channels == 2, "unexpected mixer format");
                music = SDL_mixer.Mix_LoadMUS(tone);
                sound = SDL_mixer.Mix_LoadWAV(tone);
                Require(music != IntPtr.Zero && sound != IntPtr.Zero, SDL.SDL_GetError());
                SDL_mixer.Mix_HookMusicFinished(completed);
                Require(SDL_mixer.Mix_PlayMusic(music, 0) == 0, SDL.SDL_GetError());
                Require(finished.WaitOne(5000), "music completion callback timed out");
                int channel = SDL_mixer.Mix_PlayChannel(-1, sound, 0);
                Require(channel >= 0, SDL.SDL_GetError());
                var elapsed = Stopwatch.StartNew();
                while (SDL_mixer.Mix_Playing(channel) != 0 && elapsed.ElapsedMilliseconds < 5000)
                    Thread.Sleep(10);
                Require(SDL_mixer.Mix_Playing(channel) == 0, "effect completion timed out");
            }
            finally
            {
                SDL_mixer.Mix_HookMusicFinished(null);
                SDL_mixer.Mix_HaltMusic();
                SDL_mixer.Mix_HaltChannel(-1);
                if (music != IntPtr.Zero)
                    SDL_mixer.Mix_FreeMusic(music);
                if (sound != IntPtr.Zero)
                    SDL_mixer.Mix_FreeChunk(sound);
                SDL_mixer.Mix_CloseAudio();
                GC.KeepAlive(completed);
            }
        }
    }

    private static void WriteTone(string path)
    {
        const int samples = SampleRate / 5;
        const int dataSize = samples * sizeof(short);
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + dataSize);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1); // PCM
            writer.Write((short)1); // mono
            writer.Write(SampleRate);
            writer.Write(SampleRate * sizeof(short));
            writer.Write((short)sizeof(short));
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(dataSize);
            for (int i = 0; i < samples; i++)
                writer.Write((short)(8000 * Math.Sin(2 * Math.PI * 440 * i / SampleRate)));
        }
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition)
            throw new InvalidOperationException("Audio fixture: " + reason);
    }
}
