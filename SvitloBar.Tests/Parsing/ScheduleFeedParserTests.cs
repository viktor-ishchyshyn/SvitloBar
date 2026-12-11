using SvitloBar.Core.Models;
using SvitloBar.Core.Parsing;
using SvitloBar.Tests.TestHelpers;

namespace SvitloBar.Tests.Parsing;

public sealed class ScheduleFeedParserTests
{
    private readonly ScheduleFeedParser _parser = new();
    private static readonly DateTimeOffset SampleFetchUtc = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Parse_ValidMultiRegionFeed_ParsesRegionsSubgroupsAndTomorrowRule()
    {
        var today = new DateOnly(2026, 12, 11);
        var tomorrow = new DateOnly(2026, 12, 12);

        var lvivSchedule = new Dictionary<string, Dictionary<string, Dictionary<string, object?>>>
        {
            ["1.1"] = new()
            {
                ["2026-12-11"] = TestFeedBuilder.BuildSlotsMap(
                    defaultCode: 1,
                    (TestFeedBuilder.Slot(19, 0), TestFeedBuilder.Slot(21, 0), 2)),
                ["2026-12-12"] = TestFeedBuilder.BuildSlotsMap(
                    defaultCode: 1,
                    (TestFeedBuilder.Slot(8, 0), TestFeedBuilder.Slot(10, 30), 2))
            },
            ["1.2"] = new()
            {
                // Tomorrow key absent -> Tomorrow must be null.
                ["2026-12-11"] = TestFeedBuilder.BuildSlotsMap(defaultCode: 1)
            },
            ["2.1"] = new()
            {
                // Tomorrow key present but empty {} -> Tomorrow must still be null.
                ["2026-12-11"] = TestFeedBuilder.BuildSlotsMap(defaultCode: 1),
                ["2026-12-12"] = []
            }
        };

        var kyivSchedule = new Dictionary<string, Dictionary<string, Dictionary<string, object?>>>
        {
            ["10.1"] = new() { ["2026-12-11"] = TestFeedBuilder.BuildSlotsMap(1) },
            ["2.1"] = new() { ["2026-12-11"] = TestFeedBuilder.BuildSlotsMap(1) },
            ["60.1"] = new() { ["2026-12-11"] = TestFeedBuilder.BuildSlotsMap(2) },
            ["1.1"] = new() { ["2026-12-11"] = TestFeedBuilder.BuildSlotsMap(1) },
            ["9.1"] = new() { ["2026-12-11"] = TestFeedBuilder.BuildSlotsMap(1) }
        };

        var dniproEmergency = TestFeedBuilder.BuildRegionObject(
            "dnipropetrovska-oblast",
            "Дніпропетровська область",
            "Dnipropetrovsk Region",
            emergency: true,
            schedule: null);

        string json = TestFeedBuilder.BuildFeedJson(
            today,
            tomorrow,
            TestFeedBuilder.BuildRegionObject("lvivska-oblast", "Львівська область", "Lviv Region", false, lvivSchedule),
            TestFeedBuilder.BuildRegionObject("kyiv", "Київ", "Kyiv", false, kyivSchedule),
            dniproEmergency);

        var feed = _parser.Parse(json, SampleFetchUtc);

        Assert.Equal(today, feed.DateToday);
        Assert.Equal(tomorrow, feed.DateTomorrow);
        Assert.Equal(SampleFetchUtc, feed.FetchedAtUtc);
        Assert.Equal(3, feed.Regions.Count);

        var lviv = feed.GetRegion("lvivska-oblast");
        Assert.NotNull(lviv);
        Assert.Equal("Львівська область", lviv.NameUa);
        Assert.Equal("Lviv Region", lviv.NameEn);
        Assert.False(lviv.IsEmergency);
        Assert.Equal(["1.1", "1.2", "2.1"], lviv.AvailableGroups);

        var group11 = lviv.GetGroup("1.1");
        Assert.NotNull(group11);
        Assert.NotNull(group11.Today);
        Assert.NotNull(group11.Tomorrow);
        Assert.True(group11.HasTomorrowSchedule);
        Assert.Equal(SlotState.PowerOn, group11.Today.GetSlotAt(new TimeOnly(18, 30)).State);
        Assert.Equal(SlotState.Outage, group11.Today.GetSlotAt(new TimeOnly(19, 0)).State);
        Assert.Equal(SlotState.Outage, group11.Today.GetSlotAt(new TimeOnly(20, 30)).State);
        Assert.Equal(SlotState.PowerOn, group11.Today.GetSlotAt(new TimeOnly(21, 0)).State);
        Assert.Equal(SlotState.Outage, group11.Tomorrow.GetSlotAt(new TimeOnly(10, 0)).State);

        var group12 = lviv.GetGroup("1.2");
        Assert.NotNull(group12);
        Assert.NotNull(group12.Today);
        Assert.Null(group12.Tomorrow);
        Assert.False(group12.HasTomorrowSchedule);

        var group21 = lviv.GetGroup("2.1");
        Assert.NotNull(group21);
        Assert.Null(group21.Tomorrow);

        var kyiv = feed.GetRegion("kyiv");
        Assert.NotNull(kyiv);
        Assert.Equal(["1.1", "2.1", "9.1", "10.1", "60.1"], kyiv.AvailableGroups);

        var dnipro = feed.GetRegion("dnipropetrovska-oblast");
        Assert.NotNull(dnipro);
        Assert.True(dnipro.IsEmergency);
        Assert.Empty(dnipro.Groups);
        Assert.Empty(dnipro.AvailableGroups);
    }

    [Fact]
    public void Parse_NormalizesNumericAndStringSlotCodesAndPartialDays()
    {
        var today = new DateOnly(2026, 12, 11);
        var tomorrow = new DateOnly(2026, 12, 12);

        var slots = new Dictionary<string, object?>
        {
            ["00:00"] = 1,
            ["00:30"] = 2,
            ["01:00"] = 3,
            ["01:30"] = 0,
            ["02:00"] = "yes",
            ["02:30"] = "no",
            ["03:00"] = "possible",
            ["03:30"] = "mfirst",
            ["04:00"] = "msecond",
            ["04:30"] = "definite",
            ["05:00"] = "unexpected_value",
            ["05:30"] = null,
            ["24:00"] = 2, // Invalid slot key should be ignored safely.
            ["bad"] = 1    // Invalid slot key should be ignored safely.
        };

        var schedule = new Dictionary<string, Dictionary<string, Dictionary<string, object?>>>
        {
            ["1.1"] = new() { ["2026-12-11"] = slots }
        };

        string json = TestFeedBuilder.BuildFeedJson(
            today,
            tomorrow,
            TestFeedBuilder.BuildRegionObject("ternopilska-oblast", "Тернопільська область", "Ternopil Region", false, schedule));

        var feed = _parser.Parse(json, SampleFetchUtc);
        var day = feed.GetRegion("ternopilska-oblast")!.GetGroup("1.1")!.Today!;

        Assert.Equal(48, day.Slots.Count);
        Assert.Equal(SlotState.PowerOn, day.Slots[0].State);  // 00:00 = 1
        Assert.Equal(SlotState.Outage, day.Slots[1].State);   // 00:30 = 2
        Assert.Equal(SlotState.Possible, day.Slots[2].State); // 01:00 = 3
        Assert.Equal(SlotState.Unknown, day.Slots[3].State);  // 01:30 = 0
        Assert.Equal(SlotState.PowerOn, day.Slots[4].State);  // 02:00 = "yes"
        Assert.Equal(SlotState.Outage, day.Slots[5].State);   // 02:30 = "no"
        Assert.Equal(SlotState.Possible, day.Slots[6].State); // 03:00 = "possible"
        Assert.Equal(SlotState.Possible, day.Slots[7].State); // 03:30 = "mfirst"
        Assert.Equal(SlotState.Possible, day.Slots[8].State); // 04:00 = "msecond"
        Assert.Equal(SlotState.Outage, day.Slots[9].State);   // 04:30 = "definite"
        Assert.Equal(SlotState.Unknown, day.Slots[10].State); // 05:00 = "unexpected_value"
        Assert.Equal(SlotState.Unknown, day.Slots[11].State); // 05:30 = null
        Assert.Equal(SlotState.Unknown, day.Slots[47].State); // Unspecified slot defaults to Unknown
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{not valid json")]
    [InlineData("[]")]
    [InlineData("""{"regions":[]}""")]
    [InlineData("""{"date_today":"11-12-2026","regions":[]}""")]
    [InlineData("""{"date_today":"2026-12-11"}""")]
    [InlineData("""{"date_today":"2026-12-11","regions":{}}""")]
    public void TryParse_InvalidPayloads_ReturnsFalseWithoutThrowing(string invalidJson)
    {
        bool ok = _parser.TryParse(invalidJson, SampleFetchUtc, out var feed, out var error);

        Assert.False(ok);
        Assert.Null(feed);
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.Throws<FormatException>(() => _parser.Parse(invalidJson, SampleFetchUtc));
    }

    [Fact]
    public void Parse_MissingDateTomorrow_DefaultsToDateTodayPlusOneDay()
    {
        const string json = """
        {
          "date_today": "2026-12-11",
          "regions": []
        }
        """;

        var feed = _parser.Parse(json, SampleFetchUtc);

        Assert.Equal(new DateOnly(2026, 12, 11), feed.DateToday);
        Assert.Equal(new DateOnly(2026, 12, 12), feed.DateTomorrow);
    }

    [Fact]
    public void GroupIdComparer_OrdersMultiDigitSubgroupsNaturally()
    {
        string[] input = ["10.1", "2.2", "1.2", "60.1", "2.1", "1.1", "10.2", "3.1"];

        var sorted = input.OrderBy(x => x, GroupIdComparer.Instance).ToArray();

        Assert.Equal(["1.1", "1.2", "2.1", "2.2", "3.1", "10.1", "10.2", "60.1"], sorted);
    }
}
