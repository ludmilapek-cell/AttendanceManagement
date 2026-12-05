using System.Net;
using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceManagement.IntegrationTests.Api;

/// <summary>Rules every controller follows (design D16), checked by reflection and over HTTP.</summary>
[Collection(ApiCollection.Name)]
public class ControllerConventionsTests(ApiTestHost host)
{
    private static readonly Type[] Controllers = typeof(Program).Assembly.GetTypes()
        .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
        .ToArray();

    public static TheoryData<string> Actions()
    {
        var data = new TheoryData<string>();
        foreach (var action in Controllers.SelectMany(ActionsOf))
        {
            data.Add($"{action.DeclaringType!.Name}.{action.Name}");
        }

        return data;
    }

    [Fact]
    public void Every_controller_is_an_api_controller_under_api()
    {
        Assert.NotEmpty(Controllers);
        foreach (var controller in Controllers)
        {
            Assert.NotNull(controller.GetCustomAttribute<ApiControllerAttribute>());
            var route = controller.GetCustomAttribute<RouteAttribute>()?.Template;
            Assert.True(route is not null && (route == "api" || route.StartsWith("api/", StringComparison.Ordinal)),
                $"{controller.Name} route '{route}' must be under /api");
        }
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public void Every_action_states_who_may_call_it(string actionName)
    {
        var action = Controllers.SelectMany(ActionsOf).Single(a => $"{a.DeclaringType!.Name}.{a.Name}" == actionName);

        // Public actions say so explicitly; everything else names its policy (or plain [Authorize]).
        var anonymous = action.GetCustomAttribute<AllowAnonymousAttribute>() is not null;
        var authorized = action.GetCustomAttribute<AuthorizeAttribute>() is not null ||
                         action.DeclaringType!.GetCustomAttribute<AuthorizeAttribute>() is not null;
        Assert.True(anonymous ^ authorized, $"{actionName} must have exactly one of [AllowAnonymous] or [Authorize]");
    }

    [Fact]
    public async Task Malformed_json_is_a_validation_problem_with_the_usual_code()
    {
        using var client = host.CreateClient();
        using var body = new StringContent("{ not json", Encoding.UTF8, "application/json");

        using var response = await client.PostAsync("/api/auth/login", body);

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, "validation_failed");
    }

    [Fact]
    public async Task An_unparsable_query_value_is_a_validation_problem_with_the_usual_code()
    {
        var (client, _, _) = await host.NewEmployeeAsync();

        using var response = await client.GetAsync("/api/attendance/shifts?from=yesterday&to=2026-12-04");

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, "validation_failed");
        client.Dispose();
    }

    private static IEnumerable<MethodInfo> ActionsOf(Type controller) =>
        controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && m.GetCustomAttribute<NonActionAttribute>() is null);
}
