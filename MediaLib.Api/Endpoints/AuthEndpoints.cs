using MediaLib.Api.Services;
using MediaLib.Shared;

namespace MediaLib.Api.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuth(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth").WithTags("Authentification").RequireRateLimiting("auth");

        g.MapPost("/inscription", async (InscriptionDto dto, IAuthService s) =>
                (await s.InscriptionAsync(dto)).ToHttp(p => TypedResults.Created("/api/auth/moi", p)))
            .Valide<InscriptionDto>()
            .WithName("Inscription").WithSummary("Créer un compte (rôle Membre)")
            .Produces<ProfilDto>(201).ProducesValidationProblem().ProducesProblem(400).ProducesProblem(429);

        g.MapPost("/connexion", async (ConnexionDto dto, IAuthService s) => (await s.ConnexionAsync(dto)).ToHttp())
            .Valide<ConnexionDto>()
            .WithName("Connexion").WithSummary("Se connecter : access token JWT (15 min) + refresh token")
            .Produces<AuthResponse>().ProducesProblem(401).ProducesProblem(403).ProducesProblem(429);

        g.MapPost("/refresh", async (RefreshDto dto, IAuthService s) => (await s.RefreshAsync(dto.RefreshToken)).ToHttp())
            .Valide<RefreshDto>()
            .WithName("RefreshToken").WithSummary("Renouveler l'access token (rotation du refresh token)")
            .Produces<AuthResponse>().ProducesProblem(401).ProducesProblem(429);

        g.MapPost("/deconnexion", async (RefreshDto dto, IAuthService s) => (await s.DeconnexionAsync(dto.RefreshToken)).ToHttp(_ => TypedResults.NoContent()))
            .Valide<RefreshDto>()
            .WithName("Deconnexion").WithSummary("Révoquer le refresh token")
            .Produces(204).ProducesProblem(429);

        g.MapGet("/moi", async (HttpContext ctx, IAuthService s) => (await s.ProfilAsync(ctx.User.UserId()!)).ToHttp())
            .RequireAuthorization()
            .WithName("MonProfil").WithSummary("Profil de l'utilisateur connecté")
            .Produces<ProfilDto>().ProducesProblem(401);

        g.MapPut("/moi", async (ProfilEditDto dto, HttpContext ctx, IAuthService s) => (await s.ModifierProfilAsync(ctx.User.UserId()!, dto)).ToHttp())
            .Valide<ProfilEditDto>().RequireAuthorization()
            .WithName("ModifierMonProfil").WithSummary("Modifier mon profil (nom, prénom)")
            .Produces<ProfilDto>().ProducesValidationProblem().ProducesProblem(401);

        var admin = app.MapGroup("/api/admin/utilisateurs").WithTags("Administration").RequireAuthorization(Policies.EstAdmin);

        admin.MapGet("/", async (IAdminService s) => TypedResults.Ok(await s.ListerAsync()))
            .WithName("ListerUtilisateurs").WithSummary("Liste des utilisateurs")
            .Produces<IReadOnlyList<UtilisateurAdminDto>>().ProducesProblem(401).ProducesProblem(403);

        admin.MapPut("/{id}/role", async (string id, ChangerRoleDto dto, HttpContext ctx, IAdminService s) =>
                (await s.ChangerRoleAsync(ctx.User.UserId()!, id, dto.Role)).ToHttp(_ => TypedResults.NoContent()))
            .Valide<ChangerRoleDto>()
            .WithName("ChangerRole").WithSummary("Attribuer un rôle à un utilisateur")
            .Produces(204).ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);

        admin.MapPut("/{id}/statut", async (string id, StatutDto dto, HttpContext ctx, IAdminService s) =>
                (await s.ChangerStatutAsync(ctx.User.UserId()!, id, dto.Actif)).ToHttp(_ => TypedResults.NoContent()))
            .WithName("ChangerStatut").WithSummary("Activer ou désactiver un compte")
            .Produces(204).ProducesProblem(404).ProducesProblem(409);
    }
}
