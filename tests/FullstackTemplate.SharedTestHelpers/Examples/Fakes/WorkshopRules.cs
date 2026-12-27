namespace FullstackTemplate.SharedTestHelpers.Examples.Fakes;

using FullstackTemplate.Server.Domain.TimeZones;
using FullstackTemplate.Server.Examples.Workshops;
using LeanFake;

public static class WorkshopRules
{
    public static string Title(Gen g) => $"{g.Hacker.Adjective()} {g.Hacker.Noun()} workshop";

    public static int Capacity(Gen g) => g.Random.Int(1, Workshop.CapacityMaximum);

    public static DateTimeOffset StartsAt(TimeZoneId zone, DateTimeOffset now)
        => zone.ToInstant(ZonedDate.TodayAt(zone, now).Date.AddDays(7), new TimeOnly(10, 0))!.Value;
}
