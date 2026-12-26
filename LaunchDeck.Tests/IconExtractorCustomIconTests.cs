using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using LaunchDeck.Companion;
using Xunit;

namespace LaunchDeck.Tests;

public class IconExtractorCustomIconTests
{
    [Fact]
    public void LoadCustomIcon_PngFile_ReturnsBytesAndSuccess()
    {
        var tempFile = Path.GetTempFileName();
        var pngPath = Path.ChangeExtension(tempFile, ".png");
        File.Move(tempFile, pngPath);

        try
        {
            using (var bmp = new Bitmap(16, 16))
            {
                bmp.Save(pngPath, ImageFormat.Png);
            }

            var (success, data) = IconExtractor.LoadCustomIcon(pngPath);

            Assert.True(success);
            Assert.NotNull(data);
            Assert.True(data.Length > 0);
        }
        finally
        {
            File.Delete(pngPath);
        }
    }

    [Fact]
    public void LoadCustomIcon_IcoFile_ConvertsToPngBytes()
    {
        var tempFile = Path.GetTempFileName();
        var icoPath = Path.ChangeExtension(tempFile, ".ico");
        File.Move(tempFile, icoPath);

        try
        {
            using (var icon = Icon.ExtractAssociatedIcon(@"C:\Windows\notepad.exe"))
            {
                Assert.NotNull(icon);
                using var fs = File.Create(icoPath);
                icon.Save(fs);
            }

            var (success, data) = IconExtractor.LoadCustomIcon(icoPath);

            Assert.True(success);
            Assert.NotNull(data);
            Assert.True(data.Length > 0);

            // Verify it's valid PNG by checking PNG magic bytes
            Assert.Equal(0x89, data[0]);
            Assert.Equal(0x50, data[1]);
            Assert.Equal(0x4E, data[2]);
            Assert.Equal(0x47, data[3]);
        }
        finally
        {
            File.Delete(icoPath);
        }
    }

    // Prevents: a photo set as an icon being sent to the widget at full size for every reload.
    // Also covers the conversion of formats other than PNG.
    [Theory]
    [InlineData(".png", 1024, 512, 256, 128)]
    [InlineData(".jpg", 300, 600, 128, 256)]
    [InlineData(".bmp", 40, 20, 40, 20)]
    [InlineData(".png", 2000, 1, 256, 1)]
    public void LoadCustomIcon_ReturnsAPngOfAtMost256Pixels(string extension, int width, int height, int expectedWidth, int expectedHeight)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + extension);
        try
        {
            using (var image = new Bitmap(width, height))
            {
                using (var graphics = Graphics.FromImage(image)) graphics.Clear(Color.Red);
                image.Save(path, extension == ".png" ? ImageFormat.Png : extension == ".bmp" ? ImageFormat.Bmp : ImageFormat.Jpeg);
            }

            var (success, data) = IconExtractor.LoadCustomIcon(path);

            Assert.True(success);
            using var icon = new Bitmap(new MemoryStream(data!));
            Assert.Equal(ImageFormat.Png, icon.RawFormat);
            Assert.Equal((expectedWidth, expectedHeight), (icon.Width, icon.Height));
            var corner = icon.GetPixel(0, 0);
            Assert.True(corner.A == 255 && corner.R > 240 && corner.G < 15, $"The corner is {corner}.");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LoadCustomIcon_NonexistentFile_ReturnsFailure()
    {
        var (success, data) = IconExtractor.LoadCustomIcon(@"C:\nonexistent\icon.png");

        Assert.False(success);
        Assert.Null(data);
    }

    [Fact]
    public void LoadCustomIcon_UnsupportedExtension_ReturnsFailure()
    {
        var tempFile = Path.GetTempFileName();
        var txtPath = Path.ChangeExtension(tempFile, ".txt");
        File.Move(tempFile, txtPath);

        try
        {
            File.WriteAllText(txtPath, "not an image");

            var (success, data) = IconExtractor.LoadCustomIcon(txtPath);

            Assert.False(success);
            Assert.Null(data);
        }
        finally
        {
            File.Delete(txtPath);
        }
    }
}
