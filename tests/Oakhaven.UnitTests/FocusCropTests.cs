using Oakhaven.Core;

namespace Oakhaven.UnitTests;

public sealed class FocusCropTests
{
    private const double Square = 1, Wide = 3;

    /// <summary>
    /// Where a point of the image lands inside a box under object-fit: cover and the given object-position, as the CSS
    /// specification places it: the image is scaled to cover the box, then offset by the percentage of the spare space.
    /// </summary>
    private static (double X, double Y) Drawn(int width, int height, double boxWidth, double boxHeight,
        (double X, double Y) position, double pointX, double pointY)
    {
        var scale = Math.Max(boxWidth / width, boxHeight / height);
        var (drawnWidth, drawnHeight) = (width * scale, height * scale);
        var left = (boxWidth - drawnWidth) * position.X / 100;
        var top = (boxHeight - drawnHeight) * position.Y / 100;
        return (left + pointX * scale, top + pointY * scale);
    }

    [Fact]
    public void TheLargestRectangleOfTheRatioIsCenteredOnTheFocus()
    {
        Assert.Equal((250, 0, 1000, 1000), FocusCrop.Rectangle(1500, 1000, Square, MediaFocus.Center));
        Assert.Equal((0, 250, 1500, 500), FocusCrop.Rectangle(1500, 1000, Wide, MediaFocus.Center));
        Assert.Equal((100, 0, 1000, 1000), FocusCrop.Rectangle(1500, 1000, Square, new(4000, 5000)));
        // A wide crop of a tall image keeps the full width and moves only up and down.
        Assert.Equal((0, 800, 600, 200), FocusCrop.Rectangle(600, 1200, Wide, new(0, 7500)));
    }

    [Theory]
    [InlineData(0, 5000)]
    [InlineData(10000, 5000)]
    [InlineData(5000, 0)]
    [InlineData(5000, 10000)]
    [InlineData(300, 9800)]
    [InlineData(9900, 100)]
    public void ASubjectNearAnEdgeStaysInsideEveryCrop(int x, int y)
    {
        foreach (var (width, height) in new[] { (1500, 1000), (800, 1200), (4000, 1000), (1, 1), (1, 9000), (12000, 1) })
        foreach (var ratio in new[] { Square, Wide, 9 / 16d, 100, 0.01, 1500 / 1000d })
        {
            var focus = new MediaFocus(x, y);
            var (left, top, cropWidth, cropHeight) = FocusCrop.Rectangle(width, height, ratio, focus);
            var (pointX, pointY) = (x / 10000d * width, y / 10000d * height);
            Assert.InRange(pointX, left - 1e-9, left + cropWidth + 1e-9);
            Assert.InRange(pointY, top - 1e-9, top + cropHeight + 1e-9);
            Assert.InRange(left, 0, width - cropWidth + 1e-9);
            Assert.InRange(top, 0, height - cropHeight + 1e-9);
            Assert.Equal(ratio, cropWidth / cropHeight, 9);
        }
    }

    [Theory]
    [InlineData(1500, 1000, 1.0, 4000, 5000)]
    [InlineData(1500, 1000, 3.0, 5000, 3000)]
    [InlineData(800, 1200, 1.0, 2500, 6100)]
    [InlineData(4000, 1000, 1.7777777777777777, 6200, 4400)]
    [InlineData(1500, 1000, 1.0, 9900, 200)]
    public void TheBrowserShowsExactlyTheRectangle(int width, int height, double ratio, int x, int y)
    {
        var focus = new MediaFocus(x, y);
        var (left, top, cropWidth, cropHeight) = FocusCrop.Rectangle(width, height, ratio, focus);
        var position = FocusCrop.Position(width, height, ratio, focus);
        foreach (var boxWidth in new[] { 56d, 280, 1200 })
        {
            var boxHeight = boxWidth / ratio;
            var start = Drawn(width, height, boxWidth, boxHeight, position, left, top);
            var end = Drawn(width, height, boxWidth, boxHeight, position, left + cropWidth, top + cropHeight);
            Assert.Equal((0, 0), (Math.Round(start.X, 6), Math.Round(start.Y, 6)));
            Assert.Equal((Math.Round(boxWidth, 6), Math.Round(boxHeight, 6)), (Math.Round(end.X, 6), Math.Round(end.Y, 6)));
        }
    }

    [Fact]
    public void AnUnclampedSubjectIsDrawnAtTheCenterOfTheBox()
    {
        // A square card from a landscape photo moves across; a wide header from it moves down.
        var card = FocusCrop.Position(1500, 1000, Square, new(4000, 5000));
        Assert.Equal(140, Drawn(1500, 1000, 280, 280, card, 600, 500).X, 6);
        var header = FocusCrop.Position(1500, 1000, Wide, new(5000, 3000));
        Assert.Equal(150, Drawn(1500, 1000, 900, 300, header, 750, 300).Y, 6);
    }

    [Fact]
    public void ClampedCropsShowTheRectangleExactly()
    {
        // A subject in the far corner: the box shows the rectangle that touches the image's edges.
        var (width, height) = (1500, 1000);
        var focus = new MediaFocus(9900, 9900);
        var (left, top, cropWidth, cropHeight) = FocusCrop.Rectangle(width, height, Square, focus);
        var position = FocusCrop.Position(width, height, Square, focus);
        Assert.Equal((100, 50), position);
        var corner = Drawn(width, height, 300, 300, position, left, top);
        Assert.Equal(0, corner.X, 6);
        Assert.Equal(0, corner.Y, 6);
        var far = Drawn(width, height, 300, 300, position, left + cropWidth, top + cropHeight);
        Assert.Equal(300, far.X, 6);
        Assert.Equal(300, far.Y, 6);
    }

    [Fact]
    public void MatchingShapesAreCentered() =>
        Assert.Equal((50, 50), FocusCrop.Position(1200, 1200, Square, new(0, 10000)));

    [Theory]
    [InlineData("100vw", 2, "calc(100vw * 2)")]
    [InlineData("56px", 1.5, "calc(56px * 1.5)")]
    [InlineData("(min-width: 600px) 280px, 60vw", 2, "(min-width: 600px) calc(280px * 2), calc(60vw * 2)")]
    [InlineData("(min-width: 800px) and (max-width: 1200px) calc(50vw - 20px), min(90vw, 600px)", 1.333333,
        "(min-width: 800px) and (max-width: 1200px) calc(calc(50vw - 20px) * 1.333), calc(min(90vw, 600px) * 1.333)")]
    [InlineData("100vw", 1, "100vw")]
    [InlineData("auto", 2, "auto")]
    [InlineData("AUTO, 50VW", 2, "AUTO, calc(50VW * 2)")]
    [InlineData("  (MIN-WIDTH: 600PX)   280PX ,  CALC(100VW - 2EM)  ", 2, "(MIN-WIDTH: 600PX) calc(280PX * 2), calc(CALC(100VW - 2EM) * 2)")]
    public void SizesAreScaledForTheWiderDrawnImage(string sizes, double factor, string expected) =>
        Assert.Equal(expected, FocusCrop.ScaleSizes(sizes, factor));

    [Fact]
    public void OverscanIsHowMuchWiderTheImageIsDrawnThanTheBox()
    {
        Assert.Equal(1.5, FocusCrop.Overscan(1500, 1000, Square), 9);
        Assert.Equal(1, FocusCrop.Overscan(1500, 1000, Wide), 9);
    }

    [Fact]
    public void CropsAreRegisteredOnceWithSensibleRatios()
    {
        var cms = new PageDefinitionsBuilder();
        cms.Page("standard", "Page");
        cms.ImageCrop("card", "Player card", 1, 1);
        cms.ImageCrop("header", "Page header", 3, 1);
        Assert.Throws<ArgumentException>(() => cms.ImageCrop("Card", "Again", 1, 1));
        Assert.Throws<ArgumentException>(() => cms.ImageCrop("zero", "Zero", 0, 1));
        Assert.Throws<ArgumentException>(() => cms.ImageCrop("bad key", "Bad", 1, 1));
        // Keys become CSS class names, where a dot would split the class.
        Assert.Throws<ArgumentException>(() => cms.ImageCrop("player.card", "Dotted", 1, 1));
        Assert.Throws<ArgumentException>(() => cms.ImageCrop("1up", "Digit first", 1, 1));
        var definitions = cms.Build();
        Assert.Equal(["card", "header"], definitions.ImageCrops.Select(c => c.Key));
        Assert.Equal(3, definitions.Crop("HEADER")!.Ratio);
        Assert.Null(definitions.Crop("banner"));
    }

    [Fact]
    public void OnlyStillImagesOfKnownSizeCanBeCropped()
    {
        MediaAsset Asset(string type, int? width, bool animated = false) => new(Guid.NewGuid(), "a", type, 1, "", "",
            null, true, DateTimeOffset.UnixEpoch, 1, width, width / 2, animated);
        Assert.True(Asset("image/jpeg", 100).Croppable);
        Assert.False(Asset("image/gif", 100, animated: true).Croppable);
        Assert.False(Asset("application/pdf", null).Croppable);
        Assert.False(Asset("image/png", null).Croppable);
        Assert.False(new MediaFocus(10001, 0).IsValid);
        Assert.Equal("40% across, 12.5% down", new MediaFocus(4000, 1250).Describe());
    }
}
