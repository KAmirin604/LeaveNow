using System.Buffers.Binary;

namespace LeaveNow.Infrastructure.Notifications;

/// <summary>
/// Telegram refuses a photo whose width and height add up to more than 10,000 pixels or whose sides differ by more
/// than 20 times; a full-page screenshot of a long page breaks both, so it goes as a file instead.
/// </summary>
public static class TelegramPhoto
{
    private const int MaxSidesTotal = 10_000;
    private const int MaxAspectRatio = 20;
    private static readonly byte[] PngSignature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>False for anything that isn't a PNG with a readable size, so an unknown image goes as a file.</summary>
    public static bool Fits(byte[] image)
    {
        if (image.Length < 24 || !image.AsSpan(0, 8).SequenceEqual(PngSignature))
        {
            return false;
        }

        // The IHDR chunk always comes first: width then height, big-endian, from byte 16.
        var width = BinaryPrimitives.ReadInt32BigEndian(image.AsSpan(16, 4));
        var height = BinaryPrimitives.ReadInt32BigEndian(image.AsSpan(20, 4));
        return width > 0 && height > 0
            && width + height <= MaxSidesTotal
            && Math.Max(width, height) <= MaxAspectRatio * Math.Min(width, height);
    }
}
