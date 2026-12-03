using CustomAlbums.Core;
using NVorbis;
using UnityEngine;

namespace CustomAlbums.Android;

internal static class AudioAssets
{
    // The generic resource hook expects a Texture2D, not a Sprite.
    public static Texture2D SectionIcon()
    {
        using var stream = typeof(AudioAssets).Assembly.GetManifestResourceStream("Minkyu.SectionIcon.png") ?? throw new FileNotFoundException("Embedded section icon missing");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
        {
            name = "Minkyu.SectionIcon",
            hideFlags = HideFlags.DontUnloadUnusedAsset
        };
        if (!ImageConversion.LoadImage(texture, memory.ToArray()))
        {
            UnityEngine.Object.Destroy(texture);
            throw new InvalidDataException("Unity rejected section icon");
        }

        texture.name = "IconCustomAlbums";
        return texture;
    }

    public static AudioClip Load(AlbumRecord album, bool preview)
    {
        return Create(album, preview, Decode(album, preview));
    }

    internal sealed record DecodedAudio(float[] Samples, int Channels, int SampleRate);

    internal static DecodedAudio Decode(AlbumRecord album, bool preview, CancellationToken cancellation = default)
    {
        var archive = album.Archive;
        var entry = preview ? archive.DemoEntry ?? archive.MusicEntry : archive.MusicEntry;
        using var memory = new MemoryStream(album.ReadAsset(entry, 256 * 1024 * 1024, cancellation), false);
        int channels, sampleRate, count;
        float[] samples;
        const int maxPcmSamples = 48_000 * 2 * 900;
        if (entry.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
        {
            using var decoder = new VorbisReader(memory, false);
            channels = decoder.Channels;
            sampleRate = decoder.SampleRate;
            ValidateAudioFormat(channels, sampleRate);
            var expected = checked(decoder.TotalSamples * channels);
            if (expected <= 0 || expected > maxPcmSamples)
                throw new InvalidDataException("Audio exceeds decoded sample limit");
            cancellation.ThrowIfCancellationRequested();
            samples = new float[(int)expected];
            count = 0;
            while (count < samples.Length)
            {
                cancellation.ThrowIfCancellationRequested();
                var read = decoder.ReadSamples(samples, count, Math.Min(32 * 1024, samples.Length - count));
                if (read == 0)
                    break;
                count += read;
            }
        }
        else
        {
            using var decoder = new NLayer.MpegFile(memory);
            channels = decoder.Channels;
            sampleRate = decoder.SampleRate;
            ValidateAudioFormat(channels, sampleRate);
            var expected = decoder.Length / sizeof(float);
            if (expected <= 0 || expected > maxPcmSamples)
                throw new InvalidDataException("Audio exceeds decoded sample limit");
            cancellation.ThrowIfCancellationRequested();
            samples = new float[(int)expected];
            count = 0;
            while (count < samples.Length)
            {
                cancellation.ThrowIfCancellationRequested();
                var read = decoder.ReadSamples(samples, count, Math.Min(32 * 1024, samples.Length - count));
                if (read == 0)
                    break;
                count += read;
            }
        }

        if (count < channels) throw new InvalidDataException("Audio has no complete samples.");
        count -= count % channels;
        if (count != samples.Length)
            Array.Resize(ref samples, count);
        return new DecodedAudio(samples, channels, sampleRate);
    }

    private static void ValidateAudioFormat(int channels, int sampleRate)
    {
        if (channels is < 1 or > 2 || sampleRate is < 8000 or > 192000)
            throw new InvalidDataException("Unsupported audio format");
    }

    internal static AudioClip Create(AlbumRecord album, bool preview, DecodedAudio audio)
    {
        var clip = AudioClip.Create(album.AssetPrefix + (preview ? "_demo" : "_music"), audio.Samples.Length / audio.Channels, audio.Channels, audio.SampleRate, false);
        try
        {
            if (!clip.SetData(audio.Samples, 0))
                throw new InvalidDataException("Unity rejected decoded PCM");
            return clip;
        }
        catch
        {
            UnityEngine.Object.Destroy(clip);
            throw;
        }
    }

    public static Sprite Cover(AlbumRecord album)
    {
        var archive = album.Archive;
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            if (archive.CoverEntry != null)
            {
                var bytes = album.ReadAsset(archive.CoverEntry, 32 * 1024 * 1024);
                if (bytes.Length < 24)
                    throw new InvalidDataException("Truncated artwork");
                var width = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16, 4));
                var height = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20, 4));
                if (width == 0 || height == 0 || width > 4096 || height > 4096)
                    throw new InvalidDataException("Artwork dimensions exceed 4096x4096");
                if (!ImageConversion.LoadImage(texture, bytes))
                {
                    throw new InvalidDataException("Unity rejected artwork");
                }
            }

            var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f));
            return sprite;
        }
        catch
        {
            UnityEngine.Object.Destroy(texture);
            throw;
        }
    }
}
