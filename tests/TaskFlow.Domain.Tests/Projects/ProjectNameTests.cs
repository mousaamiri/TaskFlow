using TaskFlow.Domain.Common;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Domain.Tests.Projects;

public class ProjectNameTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public void Create_rejects_blank_names(string? raw)
    {
        var ex = Assert.Throws<DomainException>(() => ProjectName.Create(raw));

        Assert.Equal("project.name.empty", ex.Code);
    }

    [Fact]
    public void Create_trims_surrounding_whitespace()
    {
        var name = ProjectName.Create("  Migration  ");

        Assert.Equal("Migration", name.Value);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(150)]
    public void Create_accepts_boundary_lengths(int length)
    {
        var name = ProjectName.Create(new string('a', length));

        Assert.Equal(length, name.Value.Length);
    }

    [Fact]
    public void Create_rejects_151_characters()
    {
        var ex = Assert.Throws<DomainException>(() => ProjectName.Create(new string('a', 151)));

        Assert.Equal("project.name.too_long", ex.Code);
    }

    [Fact]
    public void Create_measures_length_after_trim()
    {
        var padded = " " + new string('a', 150) + " ";

        Assert.Equal(150, ProjectName.Create(padded).Value.Length);
    }
}
