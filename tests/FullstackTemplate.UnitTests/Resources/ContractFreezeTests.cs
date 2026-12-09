namespace FullstackTemplate.UnitTests.Resources;

using FullstackTemplate.SharedTestHelpers.Utilities;
using Shouldly;

public class ContractFreezeTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void an_added_line_goes_on_a_line_of_its_own(bool finalNewline)
    {
        // Arrange
        var path = Path.GetTempFileName();
        string[] baseline = ["# header", "alpha"];
        if (finalNewline)
            File.WriteAllLines(path, baseline);
        else
            File.WriteAllText(path, string.Join('\n', baseline));

        // Act
        ContractFreeze.AppendLines(path, ["beta", "gamma"]);

        // Assert
        File.ReadAllLines(path).ShouldBe(["# header", "alpha", "beta", "gamma"]);
        File.Delete(path);
    }

    [Test]
    public void no_added_line_leaves_the_file_as_it_is()
    {
        // Arrange
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "alpha");

        // Act
        ContractFreeze.AppendLines(path, []);

        // Assert
        File.ReadAllText(path).ShouldBe("alpha");
        File.Delete(path);
    }
}
