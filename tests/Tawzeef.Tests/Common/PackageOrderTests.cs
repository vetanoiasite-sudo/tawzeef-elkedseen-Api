using Tawzeef.Application.Common;

namespace Tawzeef.Tests.Common;

/// <summary>2026-12-16 (product owner): a higher package is never cheaper, shorter or with fewer
/// CVs than the one below it; equal is fine.</summary>
public class PackageOrderTests
{
    private static readonly PackageOrder.Terms Basic = new("الأساسية", 120, "EGP", 15, 15);
    private static readonly PackageOrder.Terms Premium = new("المميزة", 350, "EGP", 30, null);

    [Fact]
    public void InOrder_OrEqual_IsFine()
    {
        Assert.Null(PackageOrder.Check(new("المتقدمة", 200, "EGP", 20, 30), Basic, Premium, withCvs: true));
        Assert.Null(PackageOrder.Check(new("المتقدمة", 120, "EGP", 15, 15), Basic, Premium, withCvs: true));
        Assert.Null(PackageOrder.Check(new("المتقدمة", 350, "EGP", 30, null), Basic, Premium, withCvs: true));
    }

    [Fact]
    public void CheaperThanTheOneBelow_OrDearerThanTheOneAbove_IsRefused()
    {
        Assert.Contains("الأساسية", PackageOrder.Check(new("المتقدمة", 100, "EGP", 20, 30), Basic, Premium, withCvs: true));
        Assert.Contains("المميزة", PackageOrder.Check(new("المتقدمة", 400, "EGP", 20, 30), Basic, Premium, withCvs: true));
    }

    [Fact]
    public void FewerDaysOrCvs_IsRefused_AndUnlimitedIsTheMost()
    {
        Assert.NotNull(PackageOrder.Check(new("المتقدمة", 200, "EGP", 10, 30), Basic, Premium, withCvs: true));
        Assert.NotNull(PackageOrder.Check(new("المتقدمة", 200, "EGP", 20, 5), Basic, Premium, withCvs: true));
        // The basic package can't be unlimited while a higher one has a limit.
        Assert.NotNull(PackageOrder.Check(new("الأساسية", 120, "EGP", 15, null), null, new("المتقدمة", 200, "EGP", 20, 30), withCvs: true));
        // Commercial packages have no CV limit to compare.
        Assert.Null(PackageOrder.Check(new("الأساسية", 120, "EGP", 15, null), null, new("المتقدمة", 200, "EGP", 20, 30), withCvs: false));
    }
}
