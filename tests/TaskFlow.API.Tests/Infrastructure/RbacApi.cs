using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.API.Tests.Infrastructure;

/// <summary>Shared helpers for RBAC API tests (deterministic catalog ids, logins and JSON parsing).</summary>
internal static class RbacApi
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Guid RoleId(string name) =>
        RbacCatalog.TryGetRole(name, out var role)
            ? role.Id
            : throw new InvalidOperationException($"Unknown role '{name}'.");

    public static Guid PermissionId(string code) =>
        RbacCatalog.TryGetPermission(code, out var permission)
            ? permission.Id
            : throw new InvalidOperationException($"Unknown permission '{code}'.");

    public static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    public static async Task<string[]> CurrentPermissionsAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/me/permissions");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await JsonAsync(response);
        return json.GetProperty("permissions")
            .EnumerateArray()
            .Select(element => element.GetString()!)
            .ToArray();
    }

    public static async Task<ApplicationUser> CreateUserAsync(
        TaskFlowApiFactory factory,
        params string[] roles) =>
        await TestUsers.CreateAsync(factory, roles);
}

/// <summary>
/// Resets RBAC mappings and grants to the seeded baseline before and after a test so that tests sharing the
/// SQL collection never leak role-mapping or grant state into one another.
/// </summary>
internal sealed class RbacScope : IAsyncDisposable
{
    private readonly TaskFlowApiFactory _factory;

    private RbacScope(TaskFlowApiFactory factory) => _factory = factory;

    public static async Task<RbacScope> CreateAsync(TaskFlowApiFactory factory)
    {
        await factory.ResetRbacDefaultsAsync();
        return new RbacScope(factory);
    }

    public async ValueTask DisposeAsync() => await _factory.ResetRbacDefaultsAsync();
}
