using TaskFlow.Domain.Common;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Domain.Tests.Projects;

public class ProjectTests
{
    private static readonly DateTimeOffset Now = new(2025, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Fact]
    public void Create_sets_trimmed_name_and_utc_creation_time()
    {
        var id = Guid.NewGuid();

        var project = Project.Create(id, "  Migration ", "Pilot", Now);

        Assert.Equal(id, project.Id);
        Assert.Equal("Migration", project.Name.Value);
        Assert.Equal("Pilot", project.Description);
        Assert.Equal(Now, project.CreatedAtUtc);
        Assert.Equal(TimeSpan.Zero, project.CreatedAtUtc.Offset);
    }

    [Fact]
    public void Create_converts_non_utc_time_to_utc()
    {
        var local = new DateTimeOffset(2025, 1, 2, 5, 34, 5, TimeSpan.FromHours(2.5));

        var project = Project.Create(Guid.NewGuid(), "A", null, local);

        Assert.Equal(TimeSpan.Zero, project.CreatedAtUtc.Offset);
        Assert.Equal(local.ToUniversalTime(), project.CreatedAtUtc);
    }

    [Fact]
    public void Create_rejects_blank_name()
    {
        var ex = Assert.Throws<DomainException>(() => Project.Create(Guid.NewGuid(), " ", null, Now));

        Assert.Equal("project.name.empty", ex.Code);
    }

    [Fact]
    public void Create_rejects_empty_id()
    {
        var ex = Assert.Throws<DomainException>(() => Project.Create(Guid.Empty, "A", null, Now));

        Assert.Equal("project.id.empty", ex.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_treats_blank_description_as_absent(string? description)
    {
        var project = Project.Create(Guid.NewGuid(), "A", description, Now);

        Assert.Null(project.Description);
    }

    [Fact]
    public void Create_accepts_2000_and_rejects_2001_description_characters()
    {
        var ok = Project.Create(Guid.NewGuid(), "A", new string('d', 2000), Now);
        Assert.Equal(2000, ok.Description!.Length);

        var ex = Assert.Throws<DomainException>(
            () => Project.Create(Guid.NewGuid(), "A", new string('d', 2001), Now));
        Assert.Equal("project.description.too_long", ex.Code);
    }

    [Fact]
    public void Update_replaces_name_and_description_but_keeps_creation_time()
    {
        var project = Project.Create(Guid.NewGuid(), "Old", "old", Now);

        project.Update("New", null);

        Assert.Equal("New", project.Name.Value);
        Assert.Null(project.Description);
        Assert.Equal(Now, project.CreatedAtUtc);
    }

    [Fact]
    public void Update_with_invalid_input_leaves_project_unchanged()
    {
        var project = Project.Create(Guid.NewGuid(), "Old", "old", Now);

        Assert.Throws<DomainException>(() => project.Update("New", new string('d', 2001)));
        Assert.Throws<DomainException>(() => project.Update(" ", "x"));

        Assert.Equal("Old", project.Name.Value);
        Assert.Equal("old", project.Description);
    }
}
