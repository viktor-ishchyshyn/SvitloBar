using SvitloBar.Core.Models;

namespace SvitloBar.Tests.Models;

public sealed class DomainModelsTests
{
    [Fact]
    public void HalfHourSlot_Create_FormatsBoundariesAndRejectsOutOfRangeIndex()
    {
        var first = HalfHourSlot.Create(0, SlotState.PowerOn);
        Assert.Equal("00:00", first.StartDisplay);
        Assert.Equal("00:30", first.EndDisplay);

        var last = HalfHourSlot.Create(47, SlotState.Outage);
        Assert.Equal("23:30", last.StartDisplay);
        Assert.Equal("24:00", last.EndDisplay);

        Assert.Throws<ArgumentOutOfRangeException>(() => HalfHourSlot.Create(-1, SlotState.Unknown));
        Assert.Throws<ArgumentOutOfRangeException>(() => HalfHourSlot.Create(48, SlotState.Unknown));
    }

    [Fact]
    public void DaySchedule_Constructor_ValidatesExactSlotCountAndSequentialIndices()
    {
        var date = new DateOnly(2026, 12, 11);
        var tooFew = new[] { HalfHourSlot.Create(0, SlotState.PowerOn) };

        Assert.Throws<ArgumentException>(() => new DaySchedule(date, tooFew));

        var swapped = Enumerable.Range(0, DaySchedule.SlotsPerDay)
            .Select(i => HalfHourSlot.Create(i, SlotState.PowerOn))
            .ToArray();
        (swapped[0], swapped[1]) = (swapped[1], swapped[0]);

        Assert.Throws<ArgumentException>(() => new DaySchedule(date, swapped));
    }

    [Fact]
    public void RegionSchedule_GetDisplayName_FallsBackCleanlyBetweenUkrainianEnglishAndSlug()
    {
        var emptyGroups = new Dictionary<string, GroupSchedule>();

        var full = new RegionSchedule("lvivska-oblast", "Львівська область", "Lviv Region", false, emptyGroups, []);
        Assert.Equal("Львівська область", full.GetDisplayName(preferEnglish: false));
        Assert.Equal("Lviv Region", full.GetDisplayName(preferEnglish: true));

        var englishOnly = new RegionSchedule("lvivska-oblast", "", "Lviv Region", false, emptyGroups, []);
        Assert.Equal("Lviv Region", englishOnly.GetDisplayName(preferEnglish: false));

        var slugOnly = new RegionSchedule("lvivska-oblast", "", "", false, emptyGroups, []);
        Assert.Equal("lvivska-oblast", slugOnly.GetDisplayName());
    }
}
