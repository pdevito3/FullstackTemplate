namespace FullstackTemplate.SharedTestHelpers.Examples.Fakes;

using FullstackTemplate.Server.Examples.Workshops.Dtos;
using LeanFake;

[Fake<WorkshopForCreationDto>(typeof(WorkshopRules))]
public sealed partial class FakeWorkshopForCreationDto
{
    // The fake does not know the venue, so this start can be today or outside the opening hours there. A test that
    // schedules the workshop sets StartsAt, or takes the workshop from the entity graph.
    private static DateTimeOffset StartsAt(Gen g) => g.Date.SoonOffset(30);
}
