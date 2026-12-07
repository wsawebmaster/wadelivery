using Catalog.Api.Platform.Prospects;

namespace Catalog.Api.Tests;

/// <summary>Horário de funcionamento do lead: subconjunto do opening_hours do OSM, normalizado.</summary>
public class ProspectOpeningHoursTests
{
    [Theory]
    [InlineData("Mo-Su 18:00-23:00", "Mo-Su 18:00-23:00")]
    [InlineData("Mo,Tu,We,Th,Fr 11:00-15:00, 18:00-23:00", "Mo-Fr 11:00-15:00,18:00-23:00")]
    [InlineData("Mo-Fr 11:00-15:00; Sa 11:00-15:00", "Mo-Sa 11:00-15:00")]
    [InlineData("Mo-Su 11:00-23:00; Mo off", "Tu-Su 11:00-23:00")]
    [InlineData("11:00-14:00", "Mo-Su 11:00-14:00")]
    [InlineData("Fr-Su 18:00-02:00", "Fr-Su 18:00-02:00")]
    [InlineData("Sa-Mo 8:00-12:00", "Mo 08:00-12:00; Sa-Su 08:00-12:00")]
    [InlineData("Mo-Su 00:00-24:00", "24/7")]
    [InlineData("24/7", "24/7")]
    [InlineData("Mo-Su 18:00-00:00", "Mo-Su 18:00-24:00")]
    [InlineData("  ", "")]
    [InlineData("Mo off", "")]
    public void Normalize_accepts_subset(string input, string expected) =>
        Assert.Equal(expected, OpeningHours.Normalize(input));

    [Theory]
    [InlineData("Mo-Fr 11:00-15:00; PH off")]
    [InlineData("Jan-Mar Mo 10:00-12:00")]
    [InlineData("Mo 25:00-26:00")]
    [InlineData("Mo 10:00-10:00")]
    [InlineData("Mo 10:00-14:00,12:00-16:00")]
    [InlineData("Mo 08:00-09:00,10:00-11:00,12:00-13:00,14:00-15:00")]
    [InlineData("segunda 10:00-12:00")]
    [InlineData("sunrise-sunset")]
    public void Normalize_rejects_what_the_panel_cannot_show(string input) =>
        Assert.Null(OpeningHours.Normalize(input));
}
