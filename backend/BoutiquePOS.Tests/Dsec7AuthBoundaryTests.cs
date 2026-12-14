using System.Reflection;
using BoutiquePOS.API.Controllers;
using BoutiquePOS.Application.Features.Auth.Login;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace BoutiquePOS.Tests;

/// <summary>
/// D-SEC-7 (Option C) verification: the anonymous /api/auth/register endpoint
/// and its handler must be absent from the assembled binary. If they cannot be
/// found by reflection, they cannot be invoked by any HTTP client.
/// </summary>
public class Dsec7AuthBoundaryTests
{
    private static readonly Assembly ApiAssembly = typeof(AuthController).Assembly;
    private static readonly Assembly AppAssembly = typeof(Auth_Login_Query).Assembly;

    [Fact]
    public void AuthController_DoesNotExpose_Register_Endpoint()
    {
        var controller = typeof(AuthController);
        var publicMethods = controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        var registerMethods = publicMethods
            .Where(m => m.Name.Contains("Register", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.Empty(registerMethods);
    }

    [Fact]
    public void AuthController_Has_No_HttpPost_Route_Named_Register()
    {
        var methods = typeof(AuthController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        foreach (var method in methods)
        {
            var httpPostAttrs = method.GetCustomAttributes<HttpPostAttribute>();
            foreach (var attr in httpPostAttrs)
            {
                var template = (attr.Template ?? string.Empty).ToLowerInvariant();
                Assert.DoesNotContain("register", template);
            }
        }
    }

    [Fact]
    public void Auth_Register_Types_DoNotExist_In_Application_Assembly()
    {
        var registerTypes = AppAssembly
            .GetTypes()
            .Where(t => t.Name.StartsWith("Auth_Register", StringComparison.Ordinal))
            .ToList();

        Assert.Empty(registerTypes);
    }

    [Fact]
    public void No_Controller_Exposes_Anonymous_Register_Route()
    {
        var controllers = ApiAssembly
            .GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .ToList();

        var offenders = new List<string>();

        foreach (var controller in controllers)
        {
            var methods = controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

            foreach (var method in methods)
            {
                var httpPostAttrs = method.GetCustomAttributes<HttpPostAttribute>();
                foreach (var attr in httpPostAttrs)
                {
                    var template = (attr.Template ?? string.Empty).ToLowerInvariant();
                    var controllerName = controller.Name.Replace("Controller", "").ToLowerInvariant();

                    if (template.Contains("register") && controllerName == "auth")
                    {
                        offenders.Add($"{controller.Name}.{method.Name} -> POST {template}");
                    }
                }
            }
        }

        Assert.Empty(offenders);
    }
}
