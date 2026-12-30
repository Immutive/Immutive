using System;
using System.Globalization;
using System.Linq;
using ImageResizer.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Comparison502;

[TestClass]
public sealed class Independent
{
    private static CliOptions Read(string culture, params string[] args)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            return CliOptions.Parse(args);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [TestMethod]
    public void NoDimensionsDoesNotSelectCustomSize()
    {
        var result = Read("en-US", "harbor.png");
        Assert.AreEqual(0, result.ParseErrors.Count);
        Assert.IsNull(result.Width);
        Assert.IsNull(result.Height);
    }

    [DataTestMethod]
    [DataRow("0", "23.25", 0d, 23.25d)]
    [DataRow("31.75", "0", 31.75d, 0d)]
    [DataRow("2147483647", "1", 2147483647d, 1d)]
    [DataRow("5", "2147483647", 5d, 2147483647d)]
    [DataRow("0.125", "0.25", 0.125d, 0.25d)]
    public void ValidPairPreservesBothValues(string w, string h, double x, double y)
    {
        var result = Read("en-US", "-h", h, "-w", w, "harbor.png");
        Assert.AreEqual(0, result.ParseErrors.Count);
        Assert.AreEqual((double?)x, result.Width);
        Assert.AreEqual((double?)y, result.Height);
    }

    [DataTestMethod]
    [DataRow("-w73", true)]
    [DataRow("-h83", false)]
    public void AttachedValueRetainsOmittedSide(string token, bool width)
    {
        var result = Read("en-US", token, "harbor.png");
        Assert.AreEqual(0, result.ParseErrors.Count);
        Assert.AreEqual(width ? (double?)73 : null, result.Width);
        Assert.AreEqual(width ? null : (double?)83, result.Height);
    }

    [DataTestMethod]
    [DataRow("--height", "0", "en-US")]
    [DataRow("--height", "-0.125", "en-US")]
    [DataRow("--height", "NaN", "en-US")]
    [DataRow("--width", "1e999", "en-US")]
    [DataRow("--height", "2147483647.25", "en-US")]
    [DataRow("--width", "2147483647.5", "en-US")]
    [DataRow("--height", "2,147,483,649", "en-US")]
    [DataRow("--width", "3,000,000,000", "en-HK")]
    public void InvalidSingleOptionHasOneDiagnostic(string option, string value, string culture)
    {
        var result = Read(culture, option, value, "harbor.png");
        Assert.AreEqual(1, result.ParseErrors.Count);
        Assert.IsFalse(string.IsNullOrWhiteSpace(result.ParseErrors[0]));
    }

    [TestMethod]
    public void ZeroPairDoesNotPoisonSubsequentParse()
    {
        string[] args = { "--height", "0.00", "--width", "0", "harbor.png" };
        var first = Read("en-US", args);
        var retry = Read("en-US", args);
        Assert.AreEqual(1, first.ParseErrors.Count);
        Assert.IsFalse(string.IsNullOrWhiteSpace(first.ParseErrors[0]));
        Assert.AreEqual(1, retry.ParseErrors.Count);
        Assert.AreEqual(first.ParseErrors[0], retry.ParseErrors[0]);
        args[1] = "9";
        var corrected = Read("en-US", args);
        Assert.AreEqual(0, corrected.ParseErrors.Count);
        Assert.AreEqual((double?)9, corrected.Height);
    }

    [DataTestMethod]
    [DataRow("not_a_length")]
    [DataRow("-2")]
    [DataRow("2147483651")]
    public void BadHeightStillExposesIndependentArguments(string invalid)
    {
        var result = Read("en-US", "--destination", @"D:\work area", "--width", "19",
            "--height", invalid, "one.png", @"\\.\pipe\handover", "two.png");
        Assert.AreEqual(1, result.ParseErrors.Count);
        Assert.IsFalse(string.IsNullOrWhiteSpace(result.ParseErrors[0]));
        Assert.AreEqual(@"D:\work area", result.DestinationDirectory);
        Assert.AreEqual((double?)19, result.Width);
        Assert.AreEqual("handover", result.PipeName);
        CollectionAssert.AreEqual(new[] { "one.png", "two.png" }, result.Files.ToArray());
    }

    [TestMethod]
    public void LenientCallerCanUseAnOptionLikeFileName()
    {
        var result = Read("en-US", "--panorama.png", "--width", "62");
        Assert.AreEqual(0, result.ParseErrors.Count);
        Assert.AreEqual((double?)62, result.Width);
        CollectionAssert.AreEqual(new[] { "--panorama.png" }, result.Files.ToArray());
    }
}
