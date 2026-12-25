using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TaskFlow.API.Tests.Infrastructure;

namespace TaskFlow.API.Tests.Phase11;

/// <summary>
/// Phase 11 acceptance criterion 1 (HTTP + SQL): lists, search, totals and paging never leak rows outside the
/// actor's scope. Ordering is asserted against the reader contract (tasks/projects by CreatedAtUtc descending
/// then Id ascending; members by JoinedAtUtc descending then UserId ascending).
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase11ListLeakApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Task_list_never_leaks_out_of_scope_tasks_across_pages_search_and_total()
    {
        await using var scenario = await Phase11Scenario.CreateAsync(factory);
        var projectId = scenario.ProjectP1;

        // Page 1 (pageSize=2) returns the two newest visible tasks in CreatedAtUtc-descending order.
        var page1 = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects/{projectId}/tasks?pageSize=2");
        Assert.Equal(3, page1.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            new[] { scenario.VisibleTask1, scenario.VisibleTask2 },
            page1.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToArray());

        // Page 2 returns the remaining visible task; the hidden tasks never appear.
        var page2 = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects/{projectId}/tasks?offset=2&pageSize=2");
        Assert.Equal(3, page2.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            new[] { scenario.VisibleTask3 },
            page2.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToArray());

        // Page 3 is empty and totalCount stays scoped to the visible set.
        var page3 = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects/{projectId}/tasks?offset=4&pageSize=2");
        Assert.Equal(3, page3.GetProperty("totalCount").GetInt32());
        Assert.Empty(page3.GetProperty("items").EnumerateArray());

        // Searching for a hidden task title returns nothing and does not hint that it exists.
        var hiddenSearch = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects/{projectId}/tasks?search=Delta");
        Assert.Equal(0, hiddenSearch.GetProperty("totalCount").GetInt32());
        Assert.Empty(hiddenSearch.GetProperty("items").EnumerateArray());

        // Searching for a visible title returns only the matching visible task.
        var visibleSearch = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects/{projectId}/tasks?search=Bravo");
        Assert.Equal(1, visibleSearch.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            scenario.VisibleTask2,
            Assert.Single(visibleSearch.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());

        // The detail endpoint agrees with the list: visible -> 200, hidden -> 404.
        Assert.Equal(HttpStatusCode.OK, (await scenario.EmployeeAClient.GetAsync(
            $"/api/projects/{projectId}/tasks/{scenario.VisibleTask1}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.EmployeeAClient.GetAsync(
            $"/api/projects/{projectId}/tasks/{scenario.HiddenTaskAssigned1}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.EmployeeAClient.GetAsync(
            $"/api/projects/{projectId}/tasks/{scenario.HiddenTaskUnassigned1}")).StatusCode);

        // Positive evidence: the hidden rows exist and the manager sees all seven.
        var managerList = await scenario.ManagerClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects/{projectId}/tasks?pageSize=100");
        Assert.Equal(7, managerList.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            scenario.AllProjectP1TaskIds,
            managerList.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToArray());
    }

    [Fact]
    public async Task Project_list_never_leaks_projects_without_active_membership()
    {
        await using var scenario = await Phase11Scenario.CreateAsync(factory);

        // EmployeeA is an active member of P1 and P2 but not P3.
        var orderedVisible = await scenario.ReadProjectIdsOrderedAsync([scenario.ProjectP1, scenario.ProjectP2]);

        var page1 = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>("/api/projects?pageSize=1");
        Assert.Equal(2, page1.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            new[] { orderedVisible[0] },
            page1.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToArray());

        var page2 = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>("/api/projects?offset=1&pageSize=1");
        Assert.Equal(2, page2.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            new[] { orderedVisible[1] },
            page2.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToArray());

        // Searching for the hidden project's name returns nothing.
        var hiddenSearch = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects?search={Uri.EscapeDataString("Phase11 Project P3")}");
        Assert.Equal(0, hiddenSearch.GetProperty("totalCount").GetInt32());
        Assert.Empty(hiddenSearch.GetProperty("items").EnumerateArray());

        // Positive name search: the CHARINDEX name branch returns the visible project (guards the ProjectReader
        // search fix from silently returning no name matches).
        var nameSearch = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects?search={Uri.EscapeDataString("Phase11 Project P2")}");
        Assert.Equal(1, nameSearch.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            scenario.ProjectP2,
            Assert.Single(nameSearch.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());

        // The name match is case-insensitive under the database collation.
        var caseInsensitiveSearch = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects?search={Uri.EscapeDataString("phase11 project p2")}");
        Assert.Equal(1, caseInsensitiveSearch.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            scenario.ProjectP2,
            Assert.Single(caseInsensitiveSearch.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());

        // Mixed name/description search: P1 matches by name and P2 matches by description, both in scope.
        var mixedSearch = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects?search={Uri.EscapeDataString("Phase11 Project P1")}");
        Assert.Equal(2, mixedSearch.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            orderedVisible,
            mixedSearch.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToArray());

        // Description-only search returns the matching in-scope project.
        var descriptionSearch = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects?search={Uri.EscapeDataString("shared description")}");
        Assert.Equal(1, descriptionSearch.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            scenario.ProjectP1,
            Assert.Single(descriptionSearch.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());

        // Search composes with pagination: totalCount stays scoped while pages slice the ordered matches.
        var searchPage1 = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects?search={Uri.EscapeDataString("Phase11 Project P1")}&pageSize=1");
        Assert.Equal(2, searchPage1.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            new[] { orderedVisible[0] },
            searchPage1.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToArray());

        var searchPage2 = await scenario.EmployeeAClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects?search={Uri.EscapeDataString("Phase11 Project P1")}&offset=1&pageSize=1");
        Assert.Equal(2, searchPage2.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            new[] { orderedVisible[1] },
            searchPage2.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToArray());

        // Positive evidence: the manager owns all three projects.
        var managerList = await scenario.ManagerClient.GetFromJsonAsync<JsonElement>("/api/projects?pageSize=100");
        Assert.Equal(3, managerList.GetProperty("totalCount").GetInt32());

        // Detail of the project the employee is not a member of is hidden behind 404.
        using var detail = await scenario.EmployeeAClient.GetAsync($"/api/projects/{scenario.ProjectP3}");
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
        Assert.Equal("application/problem+json", detail.Content.Headers.ContentType?.MediaType);
        Assert.Equal("project.not_found", (await RbacApi.JsonAsync(detail)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Member_list_is_scoped_to_the_requested_project_and_requires_manage_capability()
    {
        await using var scenario = await Phase11Scenario.CreateAsync(factory);
        var projectP1 = scenario.ProjectP1;

        var expectedOrder = await scenario.ReadMemberUserIdsOrderedAsync(projectP1);
        var p1Members = await scenario.ReadMembersAsync(projectP1);
        var p2Members = await scenario.ReadMembersAsync(scenario.ProjectP2);

        var list = await scenario.ManagerClient.GetFromJsonAsync<JsonElement>(
            $"/api/projects/{projectP1}/members?pageSize=100");
        Assert.Equal(p1Members.Count, list.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            expectedOrder,
            list.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("userId").GetGuid()).ToArray());

        var returnedIds = list.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("userId").GetGuid())
            .ToHashSet();

        // Positive evidence: P2 has its own members that must not appear in the P1 list.
        var p2OnlyIds = p2Members
            .Select(member => member.UserId)
            .Where(id => p1Members.All(member => member.UserId != id))
            .ToArray();
        Assert.NotEmpty(p2OnlyIds);
        Assert.All(p2OnlyIds, id => Assert.DoesNotContain(id, returnedIds));

        // Non-managers lack Members.Manage and get 403 without leaking the member list.
        foreach (var client in new[] { scenario.LeaderClient, scenario.EmployeeAClient })
        {
            using var forbidden = await client.GetAsync($"/api/projects/{projectP1}/members");
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            Assert.Equal("application/problem+json", forbidden.Content.Headers.ContentType?.MediaType);
            Assert.Equal("auth.forbidden", (await RbacApi.JsonAsync(forbidden)).GetProperty("code").GetString());
        }
    }
}
