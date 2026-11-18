using ForgeSuite.Modules.Core.Domain;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ForgeSuite.Modules.Core.Infrastructure.Organization;

/// <summary>
/// Demo organisation for Development and the Demo stack (enabled by Seed:DemoOrganization=true). Idempotent: anything that
/// already exists (by department code, position title within its department, or user subject) is reused.
/// Users match the demo accounts in deploy/keycloak/forgesuite-realm.json (ADR-011): their Keycloak user
/// ids, which are the tokens' "sub", are fixed there and listed in <see cref="KeycloakDemoUserIds"/>.
/// <code>
/// IT              Head of IT (40) ← dave · IT Manager (30) → Head of IT ← carol
/// ├ IT-INFRA      Infra Team Lead (20) → IT Manager ← bob · Infra Engineer (10) → Team Lead ← alice
/// └ IT-SUP        Support Lead (20) → IT Manager ← ivan · Support Engineer (10) → Support Lead ← heidi (both SupportAgent)
/// FIN             Head of Finance (40) ← erin · Finance Analyst (10) → Head of Finance ← frank
/// OPS             Warehouse Operator (10) ← grace (Keycloak role InventoryOperator: maintains the catalog, moves stock)
/// </code>
/// </summary>
internal sealed class DemoOrganizationSeeder(CoreDbContext db, TimeProvider clock, ILogger<DemoOrganizationSeeder> logger)
{
    /// <summary>Username → Keycloak user id, as imported from the realm file. Keep the two in sync.</summary>
    internal static readonly IReadOnlyDictionary<string, string> KeycloakDemoUserIds = new Dictionary<string, string>
    {
        ["alice"] = "de000000-0000-4000-8000-000000000001",
        ["bob"] = "de000000-0000-4000-8000-000000000002",
        ["carol"] = "de000000-0000-4000-8000-000000000003",
        ["dave"] = "de000000-0000-4000-8000-000000000004",
        ["erin"] = "de000000-0000-4000-8000-000000000005",
        ["frank"] = "de000000-0000-4000-8000-000000000006",
        ["grace"] = "de000000-0000-4000-8000-000000000008", // 7 is admin, who has no demo position
        ["heidi"] = "de000000-0000-4000-8000-000000000009",
        ["ivan"] = "de000000-0000-4000-8000-000000000010",
    };

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var it = await DepartmentAsync("IT", "Information Technology", parent: null, cancellationToken);
        var infra = await DepartmentAsync("IT-INFRA", "Infrastructure", parent: it, cancellationToken);
        var support = await DepartmentAsync("IT-SUP", "IT Support", parent: it, cancellationToken); // IncidentHub's team (ADR-017)
        var finance = await DepartmentAsync("FIN", "Finance", parent: null, cancellationToken);
        var operations = await DepartmentAsync("OPS", "Operations", parent: null, cancellationToken);

        var headOfIt = await PositionAsync(it, "Head of IT", 40, reportsTo: null, cancellationToken);
        var itManager = await PositionAsync(it, "IT Manager", 30, headOfIt, cancellationToken);
        var teamLead = await PositionAsync(infra, "Infra Team Lead", 20, itManager, cancellationToken);
        var engineer = await PositionAsync(infra, "Infra Engineer", 10, teamLead, cancellationToken);
        var supportLead = await PositionAsync(support, "Support Lead", 20, itManager, cancellationToken);
        var supportEngineer = await PositionAsync(support, "Support Engineer", 10, supportLead, cancellationToken);
        var headOfFinance = await PositionAsync(finance, "Head of Finance", 40, reportsTo: null, cancellationToken);
        var analyst = await PositionAsync(finance, "Finance Analyst", 10, headOfFinance, cancellationToken);
        var warehouseOperator = await PositionAsync(operations, "Warehouse Operator", 10, reportsTo: null, cancellationToken);

        await HolderAsync("dave", "Dave (Head of IT)", headOfIt, cancellationToken);
        await HolderAsync("carol", "Carol (IT Manager)", itManager, cancellationToken);
        await HolderAsync("bob", "Bob (Infra Team Lead)", teamLead, cancellationToken);
        await HolderAsync("alice", "Alice (Infra Engineer)", engineer, cancellationToken);
        await HolderAsync("erin", "Erin (Head of Finance)", headOfFinance, cancellationToken);
        await HolderAsync("frank", "Frank (Finance Analyst)", analyst, cancellationToken);
        await HolderAsync("grace", "Grace (Warehouse Operator)", warehouseOperator, cancellationToken);
        await HolderAsync("ivan", "Ivan (Support Lead)", supportLead, cancellationToken);
        await HolderAsync("heidi", "Heidi (Support Engineer)", supportEngineer, cancellationToken);

        logger.LogInformation(
            "Demo organisation is in place (IT, IT-INFRA, IT-SUP, FIN, OPS; users alice, bob, carol, dave, erin, frank, grace, heidi, ivan).");
    }

    private async Task<Department> DepartmentAsync(string code, string name, Department? parent, CancellationToken cancellationToken)
    {
        var existing = await db.Departments.SingleOrDefaultAsync(x => x.Code == code, cancellationToken);
        if (existing is not null)
            return existing;

        var department = new Department(code, name, parent);
        db.Departments.Add(department);
        await db.SaveChangesAsync(cancellationToken);
        return department;
    }

    private async Task<Position> PositionAsync(Department department, string title, int rank, Position? reportsTo, CancellationToken cancellationToken)
    {
        var existing = await db.Positions.SingleOrDefaultAsync(x => x.DepartmentId == department.Id && x.Title == title, cancellationToken);
        if (existing is not null)
            return existing;

        var position = new Position(department, title, rank, reportsTo);
        db.Positions.Add(position);
        await db.SaveChangesAsync(cancellationToken);
        return position;
    }

    private async Task HolderAsync(string username, string displayName, Position position, CancellationToken cancellationToken)
    {
        var subject = KeycloakDemoUserIds[username];
        var user = await db.AppUsers.SingleOrDefaultAsync(x => x.ExternalSubjectId == subject, cancellationToken);
        if (user is null)
        {
            // Before ADR-011, dev tokens from `dotnet user-jwts` used the username as "sub". Re-link that row
            // instead of creating a second "alice": it keeps her id, positions, requests and history.
            var legacy = await db.AppUsers.SingleOrDefaultAsync(x => x.ExternalSubjectId == username, cancellationToken);
            if (legacy is not null)
            {
                legacy.RelinkTo(subject);
                user = legacy;
                logger.LogInformation("Re-linked demo user {Username} to Keycloak id {Subject}.", username, subject);
            }
            else
            {
                user = AppUser.PreProvision(subject, displayName, email: $"{username}@forgesuite.local", clock);
                db.AppUsers.Add(user);
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        var active = await db.PositionAssignments.Where(x => x.UserId == user.Id && x.EndsOnUtc == null).ToListAsync(cancellationToken);
        if (active.Any(a => a.PositionId == position.Id))
            return;

        var (added, _) = new UserAssignments(user.Id, active).Assign(position, makePrimary: false, clock);
        db.PositionAssignments.Add(added);
        await db.SaveChangesAsync(cancellationToken);
    }
}
