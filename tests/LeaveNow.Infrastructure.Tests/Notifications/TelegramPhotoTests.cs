using System.Buffers.Binary;
using LeaveNow.Infrastructure.Notifications;

namespace LeaveNow.Infrastructure.Tests.Notifications;

public class TelegramPhotoTests
{
    /// <summary>The PNG signature and size header, which is all <see cref="TelegramPhoto"/> reads.</summary>
    public static byte[] PngOfSize(int width, int height)
    {
        var png = new byte[33];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(png, 0);
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(8, 4), 13);
        "IHDR"u8.CopyTo(png.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20, 4), height);
        return png;
    }

    [Theory]
    [InlineData(1398, 783, true)]
    [InlineData(1376, 3423, true)]
    [InlineData(915, 10667, false)]
    [InlineData(400, 9000, false)]
    public void A_screenshot_is_a_photo_only_within_telegrams_size_limits(int width, int height, bool fits)
    {
        Assert.Equal(fits, TelegramPhoto.Fits(PngOfSize(width, height)));
    }

    [Fact]
    public void Anything_that_is_not_a_readable_png_goes_as_a_file()
    {
        Assert.False(TelegramPhoto.Fits([0x89, (byte)'P', (byte)'N', (byte)'G']));
        Assert.False(TelegramPhoto.Fits(new byte[64]));
    }
}
