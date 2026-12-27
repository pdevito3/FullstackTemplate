namespace FullstackTemplate.SharedTestHelpers.Examples.Fakes;

using LeanFake;

public static class VenueRules
{
    private static readonly string[] TimeZones =
        ["Pacific/Tongatapu", "Asia/Tokyo", "Europe/Berlin", "America/Chicago", "America/Los_Angeles", "Pacific/Honolulu"];

    public static string Name(Gen g) => $"{g.Address.City()} {g.PickRandom("Hall", "Studio", "Library", "Loft")}";

    public static string TimeZone(Gen g) => g.PickRandom(TimeZones);
}
