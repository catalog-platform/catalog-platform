using Catalog.Api.Http;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Catalog.IntegrationTests;

internal sealed class TestEndpoints : IEndpointContributor
{
    public void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/__test/boom", () =>
        {
            throw new InvalidOperationException(
                "SENTINEL_SECRET_DETAIL contato SENTINEL_EXC@sentinel.test em C:\\segredo\\caminho.cs SELECT * FROM tabela");
        }).ExcludeFromDescription();

        endpoints.MapGet("/__test/slow", async (HttpContext context) =>
        {
            await Task.Delay(Timeout.Infinite, context.RequestAborted);
        }).ExcludeFromDescription();

        endpoints.MapPost("/__test/read", async (HttpContext context) =>
        {
            await context.Request.Body.CopyToAsync(Stream.Null);
            return Results.Ok();
        }).ExcludeFromDescription();

        // Rota de TENANT de teste (as reais chegam na S4): exige sessão. A chave de serviço NÃO pode autorizá-la.
        endpoints.MapGet("/api/v1/tenant/__probe", (HttpContext context) =>
            context.Request.Headers["X-Test-Session"] == "valid"
                ? Results.Ok()
                : new ProblemResult(Catalog.Application.Errors.ErrorCatalog.Get(Catalog.Application.Errors.ErrorCodes.AuthSessionExpired))).ExcludeFromDescription();

        // Claims do ticket de sessão (S5a): prova mfa_at_utc, reauth_at_utc e demais claims próprios sem decodificar o cookie à mão.
        endpoints.MapGet("/__test/claims", (HttpContext context) =>
            Results.Ok(new { claims = context.User.Claims.Select(c => new { type = c.Type, value = c.Value }).ToArray() })).ExcludeFromDescription();

        // Lê o cookie do 2º fator (S3): prova a validade de 5 min sem depender do fluxo de verificação (S5a).
        endpoints.MapGet("/__test/2fa", async (HttpContext context) =>
        {
            var result = await context.AuthenticateAsync(Microsoft.AspNetCore.Identity.IdentityConstants.TwoFactorUserIdScheme);
            return Results.Ok(new { succeeded = result.Succeeded });
        }).ExcludeFromDescription();

        // Sessão de operador COM mfa_at_utc (o que a S5a fará depois de verificar o código): só o host de teste a emite.
        endpoints.MapGet("/__test/operator-session/{id:guid}", async (Guid id, HttpContext context) =>
        {
            var users = context.RequestServices.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Catalog.Infrastructure.Identity.AppUser>>();
            var user = (await users.FindByIdAsync(id.ToString()))!;
            await context.RequestServices.GetRequiredService<Catalog.Infrastructure.Identity.SessionService>()
                .SignInAsync(context, user, context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow());
            return Results.Ok();
        }).ExcludeFromDescription();

        // Sonda de modo de banco (S5b): pede escrita ao ITenantUnitOfWork e devolve o transaction_read_only que o BANCO viu.
        endpoints.MapGet("/api/v1/tenant/__mode-probe", async (Catalog.Application.Persistence.ITenantUnitOfWork uow, Catalog.Infrastructure.Persistence.TenantDbContext db, CancellationToken ct) =>
            Results.Ok(new
            {
                readOnly = await uow.ExecuteAsync(
                    Catalog.Application.Persistence.AccessMode.Write,
                    async token => (await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                        Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.SqlQueryRaw<string>(db.Database, "SELECT current_setting('transaction_read_only') AS \"Value\""), token))[0],
                    ct),
            }))
            .RequireTenantPermission(Catalog.Application.Tenants.Permissions.MembersRead).ExcludeFromDescription();

        // Operador COM mfa_at_utc e com um grant_id ARBITRÁRIO no ticket (S5b): o middleware tem de reler o grant e recusar o que não vale.
        endpoints.MapGet("/__test/grant-session/{id:guid}/{tenantId:guid}/{grantId:guid}", async (Guid id, Guid tenantId, Guid grantId, HttpContext context) =>
        {
            var users = context.RequestServices.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Catalog.Infrastructure.Identity.AppUser>>();
            var user = (await users.FindByIdAsync(id.ToString()))!;
            var sessions = context.RequestServices.GetRequiredService<Catalog.Infrastructure.Identity.SessionService>();
            await sessions.SignInAsync(context, user, context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow());
            await sessions.ActivateGrantAsync(context, tenantId, grantId);
            return Results.Ok();
        }).ExcludeFromDescription();

        // Ticket FORJADO de operador sem mfa_at_utc: o validador precisa recusá-lo (defesa em profundidade).
        endpoints.MapGet("/__test/operator-session-nomfa/{id:guid}", async (Guid id, HttpContext context) =>
        {
            var users = context.RequestServices.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Catalog.Infrastructure.Identity.AppUser>>();
            var user = (await users.FindByIdAsync(id.ToString()))!;
            var principal = await context.RequestServices.GetRequiredService<Microsoft.AspNetCore.Identity.SignInManager<Catalog.Infrastructure.Identity.AppUser>>().CreateUserPrincipalAsync(user);
            var now = context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
            ((System.Security.Claims.ClaimsIdentity)principal.Identity!).AddClaim(Catalog.Infrastructure.Identity.SessionClaims.Timestamp(Catalog.Infrastructure.Identity.SessionClaims.AuthStartUtc, now));
            await context.SignInAsync(Microsoft.AspNetCore.Identity.IdentityConstants.ApplicationScheme, principal,
                new AuthenticationProperties { IssuedUtc = now, ExpiresUtc = now.AddMinutes(15) });
            return Results.Ok();
        }).ExcludeFromDescription();

        // Ticket com claims de papel FORJADOS (role/ClaimTypes.Role/tenant_role/permissoes) para um usuario comum: o papel NUNCA vem do claim.
        endpoints.MapGet("/__test/forged-session/{id:guid}/{tenant:guid}", async (Guid id, Guid tenant, HttpContext context) =>
        {
            var users = context.RequestServices.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Catalog.Infrastructure.Identity.AppUser>>();
            var user = (await users.FindByIdAsync(id.ToString()))!;
            var principal = await context.RequestServices.GetRequiredService<Microsoft.AspNetCore.Identity.SignInManager<Catalog.Infrastructure.Identity.AppUser>>().CreateUserPrincipalAsync(user);
            var now = context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
            var identity = (System.Security.Claims.ClaimsIdentity)principal.Identity!;
            identity.AddClaim(Catalog.Infrastructure.Identity.SessionClaims.Timestamp(Catalog.Infrastructure.Identity.SessionClaims.AuthStartUtc, now));
            identity.AddClaim(new System.Security.Claims.Claim(Catalog.Infrastructure.Identity.SessionClaims.ActiveTenant, tenant.ToString()));
            foreach (var (type, value) in new[]
            {
                ("role", "owner"), (System.Security.Claims.ClaimTypes.Role, "owner"), ("roles", "owner"), ("tenant_role", "owner"),
                ("permission", "members.manage"), ("permissions", "members.manage"), ("members.manage", "true"), ("scope", "members.manage"),
            })
            {
                identity.AddClaim(new System.Security.Claims.Claim(type, value));
            }

            await context.SignInAsync(Microsoft.AspNetCore.Identity.IdentityConstants.ApplicationScheme, principal,
                new AuthenticationProperties { IssuedUtc = now, ExpiresUtc = now.AddHours(1) });
            return Results.Ok();
        }).ExcludeFromDescription();

        endpoints.MapGet("/__test/items/{id}", (string id) => Results.Ok(id)).ExcludeFromDescription();

        endpoints.MapPost("/__test/echo", (HttpContext context, ILogger<TestEndpoints> logger) =>
        {
            var h = context.Request.Headers;
            // Registra cada cabeçalho sensível POR NOME, com o valor cru: só a redação evita o vazamento.
            logger.LogInformation(
                "Cabecalhos {Authorization} {Cookie} {XServiceKey} {SetCookie} {Email}",
                h.Authorization.ToString(),
                h.Cookie.ToString(),
                h["X-Service-Key"].ToString(),
                "sid=SENTINEL_SETCOOKIE",
                "SENTINEL_LOG_EMAIL");
            logger.LogInformation("Contato {@Dados} {@Headers}", new { Email = "SENTINEL_OBJ", Phone = "SENTINEL_FONE" }, h);
            context.Response.Headers.SetCookie = "sid=SENTINEL_SETCOOKIE; HttpOnly";
            return Results.Ok();
        }).ExcludeFromDescription();
    }
}
