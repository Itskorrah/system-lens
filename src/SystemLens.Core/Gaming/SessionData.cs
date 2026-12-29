using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SystemLens.Core.Gaming;

/// <summary>How a session is kept in the history file: JSON, rounded to what matters and compressed.</summary>
public static class SessionData
{
    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, IgnoreReadOnlyProperties = true };

    public static byte[] Write(GameSession session)
    {
        GameSession rounded = session with { Timeline = [.. session.Timeline.Select(Round)] };
        using var bytes = new MemoryStream();
        using (var brotli = new BrotliStream(bytes, CompressionLevel.Optimal))
        {
            JsonSerializer.Serialize(brotli, rounded, Options);
        }

        return bytes.ToArray();
    }

    public static GameSession? Read(byte[] data)
    {
        try
        {
            using var brotli = new BrotliStream(new MemoryStream(data), CompressionMode.Decompress);
            return JsonSerializer.Deserialize<GameSession>(brotli, Options);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or IOException or InvalidDataException)
        {
            return null;
        }
    }

    private static SessionSecond Round(SessionSecond s)
    {
        static double? To(double? value, int digits) => value is { } v ? Math.Round(v, digits) : null;
        return s with
        {
            AverageMilliseconds = To(s.AverageMilliseconds, 3),
            LongestMilliseconds = To(s.LongestMilliseconds, 2),
            Graphics = To(s.Graphics, 1),
            AppGraphics = To(s.AppGraphics, 1),
            Processor = To(s.Processor, 1),
            BusiestThread = To(s.BusiestThread, 1),
            MemoryAvailablePercent = To(s.MemoryAvailablePercent, 1),
            PagesRead = To(s.PagesRead, 0),
            VideoMemoryPercent = To(s.VideoMemoryPercent, 1),
            ScreenDelay = To(s.ScreenDelay, 1),
            Detail = s.Detail?.Rounded(),
        };
    }
}
