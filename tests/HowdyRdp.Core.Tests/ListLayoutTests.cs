using HowdyRdp.Core.Models;
using Xunit;

namespace HowdyRdp.Core.Tests;

public sealed class ListLayoutTests
{
    [Fact]
    public void OldSettings_WithoutLayout_GetDefaults()
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"HelloSkipMinutes\":0,\"MainList\":null}")!.Normalize();
        Assert.Equal(ListLayout.DefaultName, settings.MainList.NameWidth);
        Assert.Equal(ListLayout.DefaultDetail, settings.MainList.DetailWidth);
    }

    [Fact]
    public void Widths_AreKeptInRange()
    {
        var layout = new ListLayout { NameWidth = 5, TagsWidth = 0, AddressWidth = 5000, DetailWidth = 100 }.Normalize();
        Assert.Equal(ListLayout.MinColumn, layout.NameWidth);
        Assert.Equal(ListLayout.DefaultTags, layout.TagsWidth);
        Assert.Equal(ListLayout.MaxColumn, layout.AddressWidth);
        Assert.Equal(ListLayout.MinDetail, layout.DetailWidth);
    }
}
