using Mapster;
using TaskFlow.Application.Contracts;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.Application.Common.Mapping;

/// <summary>
/// Explicit in-memory mappings owned by the Application layer. EF Core read projections stay hand-written
/// in Infrastructure (so value-object access and SQL translation remain predictable); these configs cover
/// Domain-to-DTO mapping when a projection is not used and the generic paged-result mapping.
/// </summary>
public sealed class ApplicationMappingConfig : IRegister
{
    public void Register(TypeAdapterConfig config)
    {
        config.NewConfig<Project, ProjectDto>()
            .Map(destination => destination.Name, source => source.Name.Value);

        config.NewConfig<ProjectMember, ProjectMemberDto>();

        config.NewConfig<TaskItem, TaskDto>();

        config.NewConfig(typeof(PagedResult<>), typeof(PagedResult<>));
    }
}
