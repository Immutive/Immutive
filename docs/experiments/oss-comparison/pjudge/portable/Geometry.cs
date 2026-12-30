using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ImageResizer.Models;

internal partial class Scale(double w, double h, ResizeFit f, ResizeUnit u)
{
    public double Width => w;
    public double Height => h;
    public ResizeFit Fit => f;
    public ResizeUnit Unit => u;
}

internal struct BitmapBounds { public uint X, Y, Width, Height; }
internal record Input(Scale SelectedSize, bool ShrinkOnly = false, bool IgnoreOrientation = false);

internal partial class Geometry(Input data)
{
    private readonly Input _settings = data;
    public (uint, uint, BitmapBounds?, bool) Run(int w = 320, int h = 160) => CalculateDimensions(w, h, 96, 96);
}

[TestClass]
public sealed class GeometryCases
{
    [DataTestMethod]
    [DataRow(ResizeFit.Fit, 0d)]
    [DataRow(ResizeFit.Stretch, 14.5)]
    public void EvenMidpoint(ResizeFit fit, double height)
    {
        var (x, y, _, _) = new Geometry(new Input(new Scale(14.5, height, fit, ResizeUnit.Pixel))).Run(35, 35);
        Assert.AreEqual((14u, 14u), (x, y));
    }

    [DataTestMethod]
    [DataRow(2147483648d)]
    [DataRow(-0.4)]
    public void ExactFailureType(double width)
    {
        var test = new Geometry(new Input(new Scale(width, 100, ResizeFit.Stretch, ResizeUnit.Pixel)));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => test.Run());
    }

    [DataTestMethod]
    [DataRow(80d, 0d, ResizeFit.Fit, ResizeUnit.Pixel, 80, 40)]
    [DataRow(0d, 40d, ResizeFit.Fit, ResizeUnit.Pixel, 80, 40)]
    [DataRow(0.4, 40d, ResizeFit.Fill, ResizeUnit.Pixel, 1, 40)]
    [DataRow(2.5, 3.5, ResizeFit.Stretch, ResizeUnit.Pixel, 2, 4)]
    [DataRow(0d, 50d, ResizeFit.Stretch, ResizeUnit.Percent, 320, 80)]
    [DataRow(125d, 0d, ResizeFit.Fit, ResizeUnit.Percent, 400, 200)]
    public void OutputSize(double w, double h, ResizeFit fit, ResizeUnit unit, int width, int height)
    {
        var (x, y, crop, _) = new Geometry(new Input(new Scale(w, h, fit, unit), unit == ResizeUnit.Percent)).Run();
        Assert.AreEqual((uint)width, crop?.Width ?? x);
        Assert.AreEqual((uint)height, crop?.Height ?? y);
        if (crop is BitmapBounds rect)
        {
            Assert.IsTrue(rect.Width <= x && rect.Height <= y);
            Assert.AreEqual((x - rect.Width) / 2, rect.X);
            Assert.AreEqual((y - rect.Height) / 2, rect.Y);
        }
    }

    [DataTestMethod]
    [DataRow(30000000d, ResizeUnit.Inch)]
    [DataRow(2147483648d, ResizeUnit.Pixel)]
    [DataRow(-0.4, ResizeUnit.Pixel)]
    [DataRow(double.PositiveInfinity, ResizeUnit.Pixel)]
    public void BadSize(double w, ResizeUnit unit)
    {
        var test = new Geometry(new Input(new Scale(w, 100, ResizeFit.Stretch, unit)));
        try { test.Run(); }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidOperationException)
        {
            Console.WriteLine(ex.GetType().Name);
            Assert.IsFalse(string.IsNullOrWhiteSpace(ex.Message));
            return;
        }
        Assert.Fail("Dimension accepted");
    }
}
