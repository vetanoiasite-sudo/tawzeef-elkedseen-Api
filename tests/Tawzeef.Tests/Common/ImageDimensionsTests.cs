using Tawzeef.Application.Common;

namespace Tawzeef.Tests.Common;

/// <summary>Confirmed 2026-12-15 (product owner): a commercial-ad image must be at least 800×250;
/// the size is read from the file header (PNG and JPEG).</summary>
public class ImageDimensionsTests
{
    private static byte[] Png(int width, int height)
    {
        var bytes = new byte[33];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(bytes, 0);
        bytes[16] = (byte)(width >> 24); bytes[17] = (byte)(width >> 16); bytes[18] = (byte)(width >> 8); bytes[19] = (byte)width;
        bytes[20] = (byte)(height >> 24); bytes[21] = (byte)(height >> 16); bytes[22] = (byte)(height >> 8); bytes[23] = (byte)height;
        return bytes;
    }

    /// <summary>SOI, an APP0 segment to skip, then SOF0 with height/width.</summary>
    private static byte[] Jpeg(int width, int height) =>
    [
        0xFF, 0xD8,
        0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0,
        0xFF, 0xC0, 0x00, 0x11, 0x08, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 0x03,
        1, 0x22, 0, 2, 0x11, 1, 3, 0x11, 1,
    ];

    [Fact]
    public void Png_SizeIsRead() => Assert.Equal((1600, 500), ImageDimensions.TryRead(new MemoryStream(Png(1600, 500))));

    [Fact]
    public void Jpeg_SizeIsRead() => Assert.Equal((1920, 600), ImageDimensions.TryRead(new MemoryStream(Jpeg(1920, 600))));

    [Fact]
    public void NotAnImage_IsNull() => Assert.Null(ImageDimensions.TryRead(new MemoryStream("not an image at all, just text"u8.ToArray())));

    [Theory]
    [InlineData(19, 19, true)]      // the two live ads found in the review
    [InlineData(799, 500, true)]
    [InlineData(1600, 249, true)]
    [InlineData(800, 250, false)]
    [InlineData(1600, 500, false)]
    public void Minimum_Is800By250(int w, int h, bool tooSmall) => Assert.Equal(tooSmall, ImageDimensions.IsBelowAdMinimum((w, h)));
}
