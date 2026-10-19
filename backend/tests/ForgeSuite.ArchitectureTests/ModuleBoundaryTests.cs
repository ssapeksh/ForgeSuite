using System.Reflection;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Contracts.Organization;
using ForgeSuite.Modules.Core;
using ForgeSuite.Modules.DevGate;
using ForgeSuite.Modules.FlowForge;
using ForgeSuite.Modules.IncidentHub;
using ForgeSuite.Modules.StockPilot;
using NetArchTest.Rules;

namespace ForgeSuite.ArchitectureTests;

/// <summary>Enforces the module and layer rules from ADR-002.</summary>
public sealed class ModuleBoundaryTests
{
    private static readonly Dictionary<string, Assembly> Modules = new()
    {
        ["Core"] = typeof(CoreModule).Assembly,
        ["FlowForge"] = typeof(FlowForgeModule).Assembly,
        ["StockPilot"] = typeof(StockPilotModule).Assembly,
        ["IncidentHub"] = typeof(IncidentHubModule).Assembly,
        ["DevGate"] = typeof(DevGateModule).Assembly,
    };

    public static TheoryData<string> ModuleNames => new(Modules.Keys);

    private static string RootNamespace(string module) => $"ForgeSuite.Modules.{module}";

    [Theory]
    [MemberData(nameof(ModuleNames))]
    public void Module_DoesNotDependOnOtherModules(string module)
    {
        var otherModules = Modules.Keys.Where(m => m != module).Select(RootNamespace).ToArray();

        var result = Types.InAssembly(Modules[module])
            .ShouldNot().HaveDependencyOnAny(otherModules)
            .GetResult();

        AssertSuccessful(result);
    }

    [Theory]
    [MemberData(nameof(ModuleNames))]
    public void Domain_DoesNotDependOnFrameworksOrOuterLayers(string module)
    {
        var root = RootNamespace(module);

        var result = Types.InAssembly(Modules[module])
            .That().ResideInNamespace($"{root}.Domain")
            .ShouldNot().HaveDependencyOnAny(
                "Microsoft.EntityFrameworkCore",
                "Microsoft.AspNetCore",
                $"{root}.Application",
                $"{root}.Infrastructure",
                $"{root}.Api")
            .GetResult();

        AssertSuccessful(result);
    }

    [Theory]
    [MemberData(nameof(ModuleNames))]
    public void Application_DoesNotDependOnInfrastructureOrApi(string module)
    {
        var root = RootNamespace(module);

        var result = Types.InAssembly(Modules[module])
            .That().ResideInNamespace($"{root}.Application")
            .ShouldNot().HaveDependencyOnAny($"{root}.Infrastructure", $"{root}.Api")
            .GetResult();

        AssertSuccessful(result);
    }

    [Fact]
    public void BuildingBlocks_DoesNotDependOnModules()
    {
        var result = Types.InAssembly(typeof(PagedResult<>).Assembly)
            .ShouldNot().HaveDependencyOn("ForgeSuite.Modules")
            .GetResult();

        AssertSuccessful(result);
    }

    /// <summary>
    /// ADR-002 amendment: Contracts is the only bridge between modules, so it must stay a plain set of
    /// interfaces and DTOs. If it referenced a module or a framework, it would become a back door.
    /// </summary>
    [Fact]
    public void Contracts_DependOnNothingButTheBaseLibrary()
    {
        var result = Types.InAssembly(typeof(IOrganizationDirectory).Assembly)
            .ShouldNot().HaveDependencyOnAny(
                "ForgeSuite.Modules",
                "ForgeSuite.BuildingBlocks",
                "Microsoft.EntityFrameworkCore",
                "Microsoft.AspNetCore")
            .GetResult();

        AssertSuccessful(result);
    }

    private static void AssertSuccessful(TestResult result) =>
        Assert.True(result.IsSuccessful,
            "Violating types: " + string.Join(", ", result.FailingTypeNames ?? []));
}
