namespace FullstackTemplate.SharedTestHelpers.Examples.Fakes;

using FullstackTemplate.Server.Examples.Venues.Dtos;
using LeanFake;

[Fake<VenueForCreationDto>(typeof(VenueRules))]
public sealed partial class FakeVenueForCreationDto;
